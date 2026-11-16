using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-14: 트레이스 폭별 Via 크기 티어 검사.
/// 트레이스 폭에 따른 최소 Via 크기 기준:
/// - 트레이스 ≥0.3mm → Via ≥0.3mm
/// - 트레이스 ≥0.5mm → Via ≥0.4mm
/// - 트레이스 ≥0.7mm → Via ≥0.5mm
/// </summary>
public class TraceWidthViaSizeRule : IDrcRule
{
    public string RuleType => "TraceWidthViaSize";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        var drillLayer = context.DrillLayer;
        if (drillLayer == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 파일 없음" };

        float tier0Trace = (float)rule.Parameters.GetValueOrDefault("tier0_trace", 0.3);
        float tier0Via = (float)rule.Parameters.GetValueOrDefault("tier0_via", 0.3);
        float tier1Trace = (float)rule.Parameters.GetValueOrDefault("tier1_trace", 0.5);
        float tier1Via = (float)rule.Parameters.GetValueOrDefault("tier1_via", 0.4);
        float tier2Trace = (float)rule.Parameters.GetValueOrDefault("tier2_trace", 0.7);
        float tier2Via = (float)rule.Parameters.GetValueOrDefault("tier2_via", 0.5);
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

            if (nearestWidth <= 0) { count++; continue; }

            analyzedCount++;

            // Determine tier and required via size
            float requiredVia = 0;
            string tierName = "";

            if (nearestWidth >= tier2Trace)
            {
                requiredVia = tier2Via;
                tierName = $"Tier2 (트레이스≥{tier2Trace}mm)";
            }
            else if (nearestWidth >= tier1Trace)
            {
                requiredVia = tier1Via;
                tierName = $"Tier1 (트레이스≥{tier1Trace}mm)";
            }
            else if (nearestWidth >= tier0Trace)
            {
                requiredVia = tier0Via;
                tierName = $"Tier0 (트레이스≥{tier0Trace}mm)";
            }
            else
            {
                // Below minimum tier, skip
                count++;
                continue;
            }

            bool pass = hole.Diameter >= requiredVia;

            markers.Add(new DrcViolation
            {
                X = hole.Center.X, Y = hole.Center.Y,
                Detail = $"Via Ø{hole.Diameter:F3}mm, 트레이스 {nearestWidth:F3}mm, {tierName}{(pass ? " - 통과" : " - 미달")}"
            });

            if (!pass)
            {
                violations.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"Via Ø{hole.Diameter:F3}mm < {requiredVia}mm ({tierName}, 트레이스 {nearestWidth:F3}mm)"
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
                ReviewComment = $"트레이스 폭별 Via 크기 확인됨 ({analyzedCount}개 샘플)",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"트레이스 폭별 Via 크기 미달 {violations.Count}건",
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
