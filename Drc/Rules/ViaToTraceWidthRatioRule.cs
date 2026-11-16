using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-11: Via 크기 대 트레이스 폭 비율 검사.
/// 각 드릴 홀(Via)에 대해 근접 트레이스 폭을 찾고, Via 직경 >= 트레이스 폭 * minViaToTraceRatio 인지 확인합니다.
/// </summary>
public class ViaToTraceWidthRatioRule : IDrcRule
{
    public string RuleType => "ViaToTraceWidthRatio";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        var drillLayer = context.DrillLayer;
        if (drillLayer == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 파일 없음" };

        double minViaToTraceRatio = rule.Parameters.GetValueOrDefault("minViaToTraceRatio", 1.0);
        double searchRadiusMm = rule.Parameters.GetValueOrDefault("searchRadiusMm", 2.0);
        float searchR = (float)searchRadiusMm;

        var drillHoles = drillLayer.Primitives.OfType<DrillHolePrimitive>().ToList();
        if (drillHoles.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 홀 없음" };

        // Build spatial grid for copper lines
        float cellSize = searchR * 2;
        var lineGrid = new Dictionary<(int, int), List<LinePrimitive>>();

        foreach (var copperLayer in context.CopperLayers)
        {
            foreach (var prim in copperLayer.Primitives)
            {
                if (prim is LinePrimitive line && line.Width > 0)
                {
                    AddToGrid(lineGrid, line.Start, cellSize, line);
                    AddToGrid(lineGrid, line.End, cellSize, line);
                }
            }
        }

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();
        int count = 0;
        int analyzedCount = 0;

        foreach (var hole in drillHoles)
        {
            if (count >= 100) break;

            // Find nearest trace
            float nearestWidth = 0;
            float nearestDist = float.MaxValue;
            var neighbors = GetNeighbors(lineGrid, hole.Center, cellSize);

            foreach (var line in neighbors)
            {
                float distStart = Dist(hole.Center, line.Start);
                float distEnd = Dist(hole.Center, line.End);
                float dist = Math.Min(distStart, distEnd);

                if (dist < searchR && dist < nearestDist)
                {
                    nearestDist = dist;
                    nearestWidth = line.Width;
                }
            }

            if (nearestWidth <= 0) { count++; continue; } // No trace found nearby

            analyzedCount++;

            float requiredViaDia = (float)(nearestWidth * minViaToTraceRatio);
            bool pass = hole.Diameter >= requiredViaDia;

            markers.Add(new DrcViolation
            {
                X = hole.Center.X, Y = hole.Center.Y,
                Detail = $"Via Ø{hole.Diameter:F3}mm, 트레이스 {nearestWidth:F3}mm{(pass ? " - 통과" : " - 미달")}"
            });

            if (!pass)
            {
                violations.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"Via Ø{hole.Diameter:F3}mm < 트레이스 {nearestWidth:F3}mm × {minViaToTraceRatio} = {requiredViaDia:F3}mm"
                });
            }

            count++;
        }

        if (analyzedCount == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = $"Via {count}개 주변에 트레이스를 찾을 수 없음",
                Violations = markers
            };
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"Via-트레이스 폭 비율 확인됨 ({analyzedCount}개 샘플, 비율 ≥{minViaToTraceRatio})",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"Via-트레이스 폭 비율 미달 {violations.Count}건",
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

    private static float Dist(SKPoint a, SKPoint b)
    { float dx = a.X - b.X, dy = a.Y - b.Y; return MathF.Sqrt(dx * dx + dy * dy); }
}
