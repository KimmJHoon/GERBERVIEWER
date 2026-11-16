using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-15: Crystal 하부 구리 패턴 금지 검사.
/// Crystal 부품 아래 영역에 트레이스/아크가 없어야 합니다 (패드 Flash는 허용).
/// </summary>
public class NoCopperUnderCrystalRule : IDrcRule
{
    public string RuleType => "NoCopperUnderCrystal";

    private static readonly string[] CrystalKeywords = { "XTAL", "CS-", "32.768" };

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double footprintSizeMm = rule.Parameters.GetValueOrDefault("footprintSizeMm", 5.0);
        float halfSize = (float)(footprintSizeMm / 2.0);

        var crystals = context.AscData.Components
            .Where(c => IsCrystal(c.PackageName))
            .ToList();

        if (crystals.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "Crystal 부품 없음" };

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();

        foreach (var crystal in crystals)
        {
            float cx = (float)crystal.X;
            float cy = (float)crystal.Y;
            float left = cx - halfSize;
            float right = cx + halfSize;
            float top = cy - halfSize;
            float bottom = cy + halfSize;

            // Crystal이 실장된 면의 구리 레이어는 제외 (패드 연결 트레이스는 정상)
            var crystalSideLayerType = crystal.Side == ComponentSide.Top
                ? LayerType.TopCopper
                : LayerType.BottomCopper;

            bool hasCopperTrace = false;

            foreach (var copperLayer in context.CopperLayers)
            {
                // 같은 면의 구리 레이어는 스킵 (패드 연결 트레이스일 수 있음)
                if (copperLayer.LayerType == crystalSideLayerType) continue;

                foreach (var prim in copperLayer.Primitives)
                {
                    // Flash(패드)는 허용, Region은 스킵
                    if (prim is FlashPrimitive || prim is RegionPrimitive) continue;

                    // LinePrimitive 또는 ArcPrimitive만 검사
                    if (prim is not (LinePrimitive or ArcPrimitive)) continue;

                    var pb = prim.GetBounds();

                    // 빠른 필터: 바운딩박스 겹침 검사
                    if (pb.Right < left || pb.Left > right) continue;
                    if (pb.Bottom < top || pb.Top > bottom) continue;

                    hasCopperTrace = true;
                    break;
                }
                if (hasCopperTrace) break;
            }

            markers.Add(new DrcViolation
            {
                X = cx, Y = cy,
                Detail = $"{crystal.RefDes} ({crystal.PackageName}){(hasCopperTrace ? " - 구리 패턴 있음" : " - 통과")}"
            });

            if (hasCopperTrace)
            {
                violations.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{crystal.RefDes} ({crystal.PackageName}) 하부 {footprintSizeMm}mm 영역에 구리 트레이스 존재"
                });
            }
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"Crystal {crystals.Count}개 하부 구리 패턴 없음 확인",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"Crystal 하부 구리 패턴 {violations.Count}/{crystals.Count}건",
            Violations = violations
        };
    }

    private static bool IsCrystal(string packageName)
    {
        var upper = packageName.ToUpperInvariant();
        foreach (var kw in CrystalKeywords)
            if (upper.Contains(kw)) return true;
        return false;
    }
}
