using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-1: TOP면 부품 비율 검사.
/// </summary>
public class TopComponentRatioRule : IDrcRule
{
    public string RuleType => "TopComponentRatio";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double minRatio = rule.Parameters.GetValueOrDefault("minTopRatio", 0.8);
        var components = context.AscData.Components;

        int total = components.Count;
        int topCount = components.Count(c => c.Side == ComponentSide.Top);
        int botCount = total - topCount;

        // 부품 위치 마커 (상위 100개)
        var markers = components.Take(100).Select(c => new DrcViolation
        {
            X = (float)c.X, Y = (float)c.Y,
            Detail = $"{c.RefDes} ({c.PackageName}) - {(c.Side == ComponentSide.Top ? "TOP" : "BOT")}"
        }).ToList();

        if (botCount == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"모든 부품 TOP면 실장 ({topCount}개, 100%)",
                Violations = markers
            };
        }

        double ratio = (double)topCount / total;

        if (ratio >= minRatio)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"TOP {topCount}개 ({ratio:P0}), BOT {botCount}개 - 기준 {minRatio:P0} 충족",
                Violations = markers
            };
        }

        var botMarkers = components.Where(c => c.Side == ComponentSide.Bottom)
            .Take(50).Select(c => new DrcViolation
            {
                X = (float)c.X, Y = (float)c.Y,
                Detail = $"{c.RefDes} ({c.PackageName}) - BOT면"
            }).ToList();

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"TOP {topCount}개 ({ratio:P0}), BOT {botCount}개 - 기준 {minRatio:P0} 미달",
            Violations = botMarkers
        };
    }
}
