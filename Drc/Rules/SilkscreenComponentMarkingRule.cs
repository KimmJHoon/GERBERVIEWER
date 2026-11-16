using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-21: 부품 실크스크린 마킹 존재 여부 검사.
/// 각 ASC 부품에 대해 해당 면의 실크스크린 레이어에 마킹이 있는지 확인합니다.
/// </summary>
public class SilkscreenComponentMarkingRule : IDrcRule
{
    public string RuleType => "SilkscreenComponentMarking";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double searchRadiusMm = rule.Parameters.GetValueOrDefault("searchRadiusMm", 3.0);
        float searchR = (float)searchRadiusMm;

        var topSilk = context.TopSilkscreen;
        var botSilk = context.BottomSilkscreen;

        if (topSilk == null && botSilk == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "실크스크린 레이어 없음" };

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();
        int count = 0;

        foreach (var comp in context.AscData.Components)
        {
            if (count >= 100) break;

            float cx = (float)comp.X;
            float cy = (float)comp.Y;

            var silk = comp.Side == ComponentSide.Top ? topSilk : botSilk;

            // 해당 면의 실크 레이어가 없으면 판정 불가 → 스킵
            if (silk == null || silk.Primitives.Count == 0)
            {
                count++;
                continue;
            }

            bool hasMarking = false;

            foreach (var prim in silk.Primitives)
            {
                if (prim is RegionPrimitive) continue;

                var pb = prim.GetBounds();
                if (pb.Right < cx - searchR || pb.Left > cx + searchR) continue;
                if (pb.Bottom < cy - searchR || pb.Top > cy + searchR) continue;

                float dx = pb.MidX - cx;
                float dy = pb.MidY - cy;
                if (Math.Sqrt(dx * dx + dy * dy) <= searchRadiusMm)
                {
                    hasMarking = true;
                    break;
                }
            }

            markers.Add(new DrcViolation
            {
                X = cx, Y = cy,
                Detail = $"{comp.RefDes} ({comp.PackageName}){(hasMarking ? " - 마킹 있음" : " - 마킹 없음")}"
            });

            if (!hasMarking)
            {
                violations.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{comp.RefDes} ({comp.PackageName}) 실크스크린 마킹 없음 ({(comp.Side == ComponentSide.Top ? "TOP" : "BOT")})"
                });
            }

            count++;
        }

        if (markers.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = "해당 면의 실크스크린 레이어가 없어 판정 불가"
            };
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"부품 {count}개 실크스크린 마킹 확인됨",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"실크스크린 마킹 누락 {violations.Count}/{count}건",
            Violations = violations
        };
    }
}
