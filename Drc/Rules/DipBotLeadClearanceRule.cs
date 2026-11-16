using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-34: DIP/Through-Hole 부품 BOT면 리드 간격 검사.
/// Through-Hole 부품의 BOT면 리드 돌출부와 다른 BOT면 부품 간의 간격을 확인합니다.
/// </summary>
public class DipBotLeadClearanceRule : IDrcRule
{
    public string RuleType => "DipBotLeadClearance";

    // Through-hole 패키지 식별 키워드 (DipHoleClearanceRule과 동일)
    private static readonly string[] ThPackageKeywords = {
        "DIP", "SIP", "PI/AL", "PI/TH", "/TH", "HOLE",
        "TO-220", "TO220", "TO-263", "TO263", "TO-252", "D-PAK"
    };

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double minClearanceMm = rule.Parameters.GetValueOrDefault("minClearanceMm", 10.0);

        // Find TH components
        var thComponents = context.AscData.Components
            .Where(c => IsThPackage(c.PackageName))
            .ToList();

        if (thComponents.Count == 0)
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = "Through-Hole 부품 없음 (SMD 전용 보드)"
            };

        // Find BOT-side components (excluding TH components themselves for clearance targets)
        var botComponents = context.AscData.Components
            .Where(c => c.Side == ComponentSide.Bottom)
            .ToList();

        if (botComponents.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"BOT면 부품 없음, TH 부품 {thComponents.Count}개 리드 간섭 없음",
                Violations = thComponents.Select(c => new DrcViolation
                {
                    X = (float)c.X, Y = (float)c.Y,
                    Detail = $"{c.RefDes} ({c.PackageName}) - BOT면 부품 없음"
                }).ToList()
            };
        }

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();

        foreach (var th in thComponents)
        {
            float tx = (float)th.X;
            float ty = (float)th.Y;

            float closestDist = float.MaxValue;
            string closestRef = "";
            bool violated = false;

            foreach (var bot in botComponents)
            {
                // Skip self
                if (bot.RefDes == th.RefDes) continue;

                double dx = th.X - bot.X;
                double dy = th.Y - bot.Y;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);

                if (dist < closestDist)
                {
                    closestDist = dist;
                    closestRef = bot.RefDes;
                }

                if (dist < minClearanceMm && !violated)
                {
                    violations.Add(new DrcViolation
                    {
                        X = tx, Y = ty,
                        Detail = $"{th.RefDes} ({th.PackageName}) ↔ BOT {bot.RefDes} ({bot.PackageName}) 거리 {dist:F1}mm < {minClearanceMm}mm"
                    });
                    violated = true;
                }
            }

            markers.Add(new DrcViolation
            {
                X = tx, Y = ty,
                Detail = $"{th.RefDes} ({th.PackageName}) 최근접 BOT: {closestRef} {closestDist:F1}mm{(violated ? " - 미달" : " - 통과")}"
            });
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"TH 부품 {thComponents.Count}개 BOT면 리드 간격 ≥ {minClearanceMm}mm 확인",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"TH 부품 BOT면 리드 간격 미달 {violations.Count}/{thComponents.Count}건",
            Violations = violations
        };
    }

    private static bool IsThPackage(string packageName)
    {
        var upper = packageName.ToUpperInvariant();
        foreach (var kw in ThPackageKeywords)
            if (upper.Contains(kw)) return true;

        if (upper.Contains("PI") && !upper.Contains("SIP"))
        {
            int piIdx = upper.IndexOf("PI");
            if (piIdx > 0 && char.IsDigit(upper[piIdx - 1]))
                return true;
        }

        return false;
    }
}
