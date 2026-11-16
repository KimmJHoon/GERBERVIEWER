using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-9: DIP/Through-Hole 부품 삽입 홀 주변 GND Copper Clearance 검사.
/// ASC 파일의 패키지명으로 Through-Hole 부품을 식별하고,
/// 해당 부품 위치의 드릴 홀 주변 구리 간격을 확인합니다.
/// </summary>
public class DipHoleClearanceRule : IDrcRule
{
    public string RuleType => "DipHoleClearance";

    // Through-hole 패키지 식별 키워드
    private static readonly string[] ThPackageKeywords = {
        "DIP", "SIP", "PI/AL", "PI/TH", "/TH", "HOLE",
        "TO-220", "TO220", "TO-263", "TO263", "TO-252", "D-PAK"
    };

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        var drillLayer = context.DrillLayer;
        if (drillLayer == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 파일 없음" };

        double minClearance = rule.Parameters.GetValueOrDefault("minClearance", 0.15);
        float minClr = (float)minClearance;
        double searchRadiusMm = rule.Parameters.GetValueOrDefault("componentSearchRadius", 15.0);

        // ASC에서 Through-Hole 부품 찾기
        var thComponents = context.AscData.Components
            .Where(c => IsThPackage(c.PackageName))
            .ToList();

        if (thComponents.Count == 0)
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = "Through-Hole 부품 없음 (SMD 전용 보드)"
            };

        var drillHoles = drillLayer.Primitives.OfType<DrillHolePrimitive>().ToList();
        var violations = new List<DrcViolation>();
        var checkedPoints = new List<DrcViolation>();

        foreach (var comp in thComponents)
        {
            float cx = (float)comp.X;
            float cy = (float)comp.Y;

            // 이 부품 근처의 드릴 홀 찾기 (부품 중심에서 searchRadius 이내)
            var nearHoles = drillHoles
                .Where(h => Math.Abs(h.Center.X - cx) < searchRadiusMm &&
                           Math.Abs(h.Center.Y - cy) < searchRadiusMm)
                .ToList();

            bool compViolated = false;

            foreach (var hole in nearHoles)
            {
                float holeRadius = hole.Diameter / 2f;
                float closestDist = float.MaxValue;

                foreach (var copperLayer in context.CopperLayers)
                {
                    foreach (var prim in copperLayer.Primitives)
                    {
                        if (prim is RegionPrimitive) continue;

                        var pb = prim.GetBounds();
                        float checkDist = holeRadius + minClr + 1f;
                        if (pb.Right < hole.Center.X - checkDist || pb.Left > hole.Center.X + checkDist) continue;
                        if (pb.Bottom < hole.Center.Y - checkDist || pb.Top > hole.Center.Y + checkDist) continue;

                        // 패드 자체는 제외 (홀과 완전히 겹치는 패턴)
                        float edgeDist = DistanceFromCircleToRect(hole.Center, holeRadius, pb);
                        if (edgeDist < -holeRadius * 0.5f) continue; // 패드 자체

                        if (edgeDist >= 0 && edgeDist < closestDist)
                            closestDist = edgeDist;
                    }
                }

                if (closestDist < minClr && closestDist >= 0)
                {
                    if (!compViolated)
                    {
                        violations.Add(new DrcViolation
                        {
                            X = hole.Center.X, Y = hole.Center.Y,
                            Detail = $"{comp.RefDes} ({comp.PackageName}) 홀 Ø{hole.Diameter:F2}mm, GND 간격 {closestDist:F3}mm < {minClearance}mm"
                        });
                        compViolated = true;
                    }
                }
            }

            checkedPoints.Add(new DrcViolation
            {
                X = cx, Y = cy,
                Detail = $"{comp.RefDes} ({comp.PackageName}){(compViolated ? " - 미달" : " - 통과")}"
            });
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"Through-Hole 부품 {thComponents.Count}개 홀 주변 Clearance 확인됨",
                Violations = checkedPoints
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"Through-Hole 부품 Clearance 미달 {violations.Count}건",
            Violations = violations
        };
    }

    private static bool IsThPackage(string packageName)
    {
        var upper = packageName.ToUpperInvariant();
        foreach (var kw in ThPackageKeywords)
            if (upper.Contains(kw)) return true;

        // 알루미늄 캡 패턴: 숫자PI (예: 6.3PI, 8PI)
        if (upper.Contains("PI") && !upper.Contains("SIP"))
        {
            // xxPI/AL 또는 xxPI 형태
            int piIdx = upper.IndexOf("PI");
            if (piIdx > 0 && char.IsDigit(upper[piIdx - 1]))
                return true;
        }

        return false;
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
