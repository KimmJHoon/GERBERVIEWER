using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-20: 배선 패턴 굵기 급변 검사.
/// 연속된 트레이스 간 폭이 급변하는 지점을 감지합니다.
/// 패드/Via 연결부(Flash/DrillHole 근처)에서의 폭 변화는 정상이므로 제외합니다.
/// </summary>
public class TraceWidthConsistencyRule : IDrcRule
{
    public string RuleType => "TraceWidthConsistency";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        double maxRatio = rule.Parameters.GetValueOrDefault("maxWidthChangeRatio", 2.0);
        float searchRadius = (float)rule.Parameters.GetValueOrDefault("searchRadius", 0.1);
        float padExcludeRadius = (float)rule.Parameters.GetValueOrDefault("padExcludeRadius", 1.0);

        // 패드/Via 위치 수집 (이 근처에서의 폭 변화는 정상)
        var padPoints = new HashSet<(int, int)>();
        float padCell = padExcludeRadius * 2;
        foreach (var layer in context.Layers)
        {
            foreach (var prim in layer.Primitives)
            {
                if (prim is FlashPrimitive flash)
                {
                    padPoints.Add(((int)(flash.Center.X / padCell), (int)(flash.Center.Y / padCell)));
                }
                else if (prim is DrillHolePrimitive drill)
                {
                    padPoints.Add(((int)(drill.Center.X / padCell), (int)(drill.Center.Y / padCell)));
                }
            }
        }

        var violations = new List<DrcViolation>();

        foreach (var copperLayer in context.CopperLayers)
        {
            var lines = copperLayer.Primitives.OfType<LinePrimitive>().ToList();
            if (lines.Count < 2) continue;

            float cellSize = searchRadius * 4;
            var grid = new Dictionary<(int, int), List<LinePrimitive>>();
            foreach (var line in lines)
            {
                AddToGrid(grid, line.Start, cellSize, line);
                AddToGrid(grid, line.End, cellSize, line);
            }

            var seen = new HashSet<string>();

            foreach (var line in lines)
            {
                if (line.Width <= 0) continue;

                // 패드/Via 근처는 스킵 (폭 변화가 정상적)
                var padKey = ((int)(line.End.X / padCell), (int)(line.End.Y / padCell));
                bool nearPad = false;
                for (int dx = -1; dx <= 1 && !nearPad; dx++)
                    for (int dy = -1; dy <= 1 && !nearPad; dy++)
                        if (padPoints.Contains((padKey.Item1 + dx, padKey.Item2 + dy)))
                            nearPad = true;
                if (nearPad) continue;

                var neighbors = GetNeighbors(grid, line.End, cellSize);
                foreach (var other in neighbors)
                {
                    if (ReferenceEquals(line, other) || other.Width <= 0) continue;
                    if (!IsConnected(line.End, other, searchRadius)) continue;

                    float ratio = Math.Max(line.Width, other.Width) / Math.Min(line.Width, other.Width);
                    if (ratio > maxRatio)
                    {
                        string key = $"{line.End.X:F1}_{line.End.Y:F1}";
                        if (seen.Add(key))
                        {
                            violations.Add(new DrcViolation
                            {
                                X = line.End.X, Y = line.End.Y,
                                Detail = $"폭 {line.Width:F3}→{other.Width:F3}mm ({ratio:F1}x)"
                            });
                            if (violations.Count >= 50) break;
                        }
                    }
                }
                if (violations.Count >= 50) break;
            }
            if (violations.Count >= 50) break;
        }

        if (violations.Count == 0)
        {
            var outline = context.BoardOutline;
            var markers = new List<DrcViolation>();
            if (outline != null && !outline.Bounds.IsEmpty)
                markers.Add(new DrcViolation { X = outline.Bounds.MidX, Y = outline.Bounds.MidY, Detail = "확인됨" });

            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"패턴 굵기 급변 없음 (패드 연결부 제외, 최대 비율 {maxRatio}x)",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"패턴 굵기 급변 {violations.Count}건 (패드 연결부 제외)",
            Violations = violations
        };
    }

    private static void AddToGrid(Dictionary<(int, int), List<LinePrimitive>> grid,
        SKPoint pt, float cellSize, LinePrimitive line)
    {
        var key = ((int)MathF.Floor(pt.X / cellSize), (int)MathF.Floor(pt.Y / cellSize));
        if (!grid.TryGetValue(key, out var list)) { list = new(); grid[key] = list; }
        list.Add(line);
    }

    private static IEnumerable<LinePrimitive> GetNeighbors(
        Dictionary<(int, int), List<LinePrimitive>> grid, SKPoint pt, float cellSize)
    {
        int cx = (int)MathF.Floor(pt.X / cellSize), cy = (int)MathF.Floor(pt.Y / cellSize);
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
            if (grid.TryGetValue((cx + dx, cy + dy), out var list))
                foreach (var item in list) yield return item;
    }

    private static bool IsConnected(SKPoint pt, LinePrimitive b, float tol)
        => Dist(pt, b.Start) < tol || Dist(pt, b.End) < tol;

    private static float Dist(SKPoint a, SKPoint b)
    { float dx = a.X - b.X, dy = a.Y - b.Y; return MathF.Sqrt(dx * dx + dy * dy); }
}
