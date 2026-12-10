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
            // 패널 레일의 tooling 홀처럼 보드 밖에 있는 홀은 고정홀이 아님
            .Where(h => !context.BoardBoundsDetected || context.BoardBounds!.Value.Contains(h.Center))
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

                    // 감싸는 사각형이 아니라 선·원호·패드의 실제 모양까지의 거리
                    float edgeDist = DrcGeometry.DistanceToCopper(prim, hole.Center) - holeRadius;

                    // 홀과 겹치는 동박(홀 자신의 패드)은 제외하고 가장 가까운 것을 찾음
                    if (edgeDist < closestDist && edgeDist >= 0)
                        closestDist = edgeDist;
                }
            }

            // 모든 동박을 본 뒤, 실제 최소 간격으로 판정
            if (closestDist < minClr)
            {
                violations.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"고정홀 Ø{hole.Diameter:F2}mm, 최소 간격 {closestDist:F2}mm < {minClearance}mm"
                });
                holeViolated = true;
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
}
