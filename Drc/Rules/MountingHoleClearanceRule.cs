using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-32: 고정홀 주변 Clearance 검사.
/// 고정홀 가장자리에서 가장 가까운 구리 트레이스/패드까지의 거리를 측정합니다.
/// Region(구리 영역)은 제외합니다 (바운딩박스가 보드 전체라 오탐 원인).
/// </summary>
public class MountingHoleClearanceRule : IDrcRule
{
    public string RuleType => "MountingHoleClearance";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        var drillLayer = context.DrillLayer;
        if (drillLayer == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 파일 없음" };

        double minClearance = rule.Parameters.GetValueOrDefault("minClearance", 2.0);
        double mountingHoleMinDia = rule.Parameters.GetValueOrDefault("mountingHoleMinDia", 2.5);
        float minClr = (float)minClearance;

        var mountingHoles = drillLayer.Primitives
            .OfType<DrillHolePrimitive>()
            .Where(h => h.Diameter >= mountingHoleMinDia)
            .ToList();

        if (mountingHoles.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = $"고정홀 없음 (Ø≥{mountingHoleMinDia}mm)" };

        var violations = new List<DrcViolation>();
        var checkedPoints = new List<DrcViolation>();

        foreach (var hole in mountingHoles)
        {
            float holeRadius = hole.Diameter / 2f;
            float searchDist = holeRadius + minClr + 1f;
            float closestDist = float.MaxValue;
            bool holeViolated = false;

            foreach (var copperLayer in context.CopperLayers)
            {
                foreach (var prim in copperLayer.Primitives)
                {
                    // Region(구리 영역/구리 채움)은 제외 — 바운딩박스가 부정확
                    if (prim is RegionPrimitive) continue;

                    var pb = prim.GetBounds();

                    // 빠른 필터
                    if (pb.Right < hole.Center.X - searchDist || pb.Left > hole.Center.X + searchDist) continue;
                    if (pb.Bottom < hole.Center.Y - searchDist || pb.Top > hole.Center.Y + searchDist) continue;

                    float edgeDist = DistanceFromCircleToRect(hole.Center, holeRadius, pb);

                    if (edgeDist < closestDist && edgeDist >= 0)
                        closestDist = edgeDist;

                    if (edgeDist >= 0 && edgeDist < minClr && !holeViolated)
                    {
                        violations.Add(new DrcViolation
                        {
                            X = hole.Center.X, Y = hole.Center.Y,
                            Detail = $"고정홀 Ø{hole.Diameter:F2}mm, 최소 간격 {edgeDist:F2}mm < {minClearance}mm"
                        });
                        holeViolated = true;
                    }
                }
            }

            checkedPoints.Add(new DrcViolation
            {
                X = hole.Center.X, Y = hole.Center.Y,
                Detail = holeViolated
                    ? $"Ø{hole.Diameter:F2}mm - 미달"
                    : $"Ø{hole.Diameter:F2}mm - 통과 (최소 {(closestDist == float.MaxValue ? "∞" : $"{closestDist:F2}")}mm)"
            });
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"고정홀 {mountingHoles.Count}개 주변 Clearance ≥ {minClearance}mm 확인됨",
                Violations = checkedPoints
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"고정홀 Clearance 미달 {violations.Count}/{mountingHoles.Count}건",
            Violations = violations
        };
    }

    private static float DistanceFromCircleToRect(SKPoint center, float radius, SKRect rect)
    {
        float closestX = Math.Clamp(center.X, rect.Left, rect.Right);
        float closestY = Math.Clamp(center.Y, rect.Top, rect.Bottom);
        float dx = center.X - closestX;
        float dy = center.Y - closestY;
        return MathF.Sqrt(dx * dx + dy * dy) - radius;
    }
}
