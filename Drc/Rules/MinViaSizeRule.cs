using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-13: Via 크기 검사. 드릴 홀 중 최소 크기 미달 여부 확인.
/// </summary>
public class MinViaSizeRule : IDrcRule
{
    public string RuleType => "MinViaSize";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        var drillLayer = context.DrillLayer;
        if (drillLayer == null || drillLayer.Primitives.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 파일 없음" };

        double minSize = rule.Parameters.GetValueOrDefault("minDiameter", 0.3);
        var violations = new List<DrcViolation>();
        var checkedPoints = new List<DrcViolation>();

        var drillHoles = drillLayer.Primitives.OfType<DrillHolePrimitive>().ToList();
        if (drillHoles.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 홀 없음" };

        foreach (var hole in drillHoles)
        {
            if (hole.Diameter < minSize)
            {
                violations.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"Via Ø{hole.Diameter:F3}mm < {minSize}mm"
                });
            }

            // 검사한 모든 홀 위치 (상위 100개)
            if (checkedPoints.Count < 100)
            {
                checkedPoints.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"Via Ø{hole.Diameter:F3}mm"
                });
            }
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"모든 Via 홀 ≥ {minSize}mm (총 {drillHoles.Count}개)",
                Violations = checkedPoints // 통과해도 검사 위치 표시
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"최소 Via 크기 미달 {violations.Count}건 / 전체 {drillHoles.Count}개",
            Violations = violations.Take(50).ToList()
        };
    }
}
