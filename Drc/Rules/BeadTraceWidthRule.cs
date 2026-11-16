using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-18: 비드(Bead/Ferrite) 양측 트레이스 폭 일관성 검사.
/// 비드 부품 양쪽의 트레이스 폭이 유사해야 합니다 (비율 < maxWidthRatio).
/// </summary>
public class BeadTraceWidthRule : IDrcRule
{
    public string RuleType => "BeadTraceWidth";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double searchRadiusMm = rule.Parameters.GetValueOrDefault("searchRadiusMm", 3.0);
        double maxWidthRatio = rule.Parameters.GetValueOrDefault("maxWidthRatio", 2.0);
        float searchR = (float)searchRadiusMm;

        var beads = context.AscData.Components
            .Where(c => IsBead(c))
            .ToList();

        if (beads.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "비드 부품 없음" };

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
        int analyzedCount = 0;

        foreach (var bead in beads)
        {
            float cx = (float)bead.X;
            float cy = (float)bead.Y;

            // Find traces near the bead
            var nearTraces = GetNeighbors(lineGrid, new SKPoint(cx, cy), cellSize)
                .Where(l =>
                {
                    float dxS = l.Start.X - cx, dyS = l.Start.Y - cy;
                    float dxE = l.End.X - cx, dyE = l.End.Y - cy;
                    float distS = MathF.Sqrt(dxS * dxS + dyS * dyS);
                    float distE = MathF.Sqrt(dxE * dxE + dyE * dyE);
                    return Math.Min(distS, distE) < searchR;
                })
                .ToList();

            if (nearTraces.Count < 2)
            {
                markers.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{bead.RefDes} ({bead.PackageName}) - 인접 트레이스 부족"
                });
                continue;
            }

            // Get distinct widths
            var widths = nearTraces.Select(t => t.Width).Distinct().OrderBy(w => w).ToList();
            float minWidth = widths.First();
            float maxWidth = widths.Last();

            if (minWidth <= 0)
            {
                markers.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{bead.RefDes} ({bead.PackageName}) - 트레이스 폭 0"
                });
                continue;
            }

            analyzedCount++;
            double ratio = maxWidth / minWidth;
            bool pass = ratio <= maxWidthRatio;

            markers.Add(new DrcViolation
            {
                X = cx, Y = cy,
                Detail = $"{bead.RefDes} ({bead.PackageName}) 폭 {minWidth:F3}~{maxWidth:F3}mm (비율 {ratio:F1}x){(pass ? " - 통과" : " - 미달")}"
            });

            if (!pass)
            {
                violations.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{bead.RefDes} ({bead.PackageName}) 양측 폭 비율 {ratio:F1}x > {maxWidthRatio}x ({minWidth:F3}~{maxWidth:F3}mm)"
                });
            }
        }

        if (analyzedCount == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = $"비드 {beads.Count}개 주변에 트레이스를 찾을 수 없음 (내층 배선 가능성)",
                Violations = markers
            };
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"비드 {analyzedCount}개 양측 트레이스 폭 일관성 확인됨 (비율 ≤{maxWidthRatio}x)",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"비드 양측 트레이스 폭 불일치 {violations.Count}/{analyzedCount}건",
            Violations = violations
        };
    }

    private static bool IsBead(AscComponent comp)
    {
        var prefix = comp.ComponentPrefix.ToUpperInvariant();
        if (prefix is "BD" or "FB") return true;

        // Package names like 2012L, 4532L (L suffix on numeric package)
        var upper = comp.PackageName.ToUpperInvariant();
        if (upper.EndsWith("L") && upper.Length >= 5)
        {
            var numPart = upper[..^1];
            if (numPart.All(char.IsDigit))
                return true;
        }

        return false;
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
}
