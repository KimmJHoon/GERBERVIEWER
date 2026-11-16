using GerberViewer.Models;

namespace GerberViewer.Drc;

/// <summary>
/// DRC 엔진: 등록된 규칙들을 실행하고 결과를 수집합니다.
/// </summary>
public class DrcEngine
{
    private readonly Dictionary<string, IDrcRule> _ruleImplementations = new(StringComparer.OrdinalIgnoreCase);

    public DrcEngine()
    {
        // 구현된 규칙들을 자동 등록
        RegisterRule(new Rules.BoardEdgeClearanceRule());
        RegisterRule(new Rules.MinViaSizeRule());
        RegisterRule(new Rules.TopComponentRatioRule());
        RegisterRule(new Rules.MountingHoleClearanceRule());
        RegisterRule(new Rules.TraceWidthConsistencyRule());
        RegisterRule(new Rules.DipHoleClearanceRule());
        RegisterRule(new Rules.CrystalIcProximityRule());
        RegisterRule(new Rules.NonFgMountingHoleCutoffRule());
        RegisterRule(new Rules.ConnectorPin1MarkingRule());
        RegisterRule(new Rules.ViaToTraceWidthRatioRule());
        RegisterRule(new Rules.TraceWidthViaSizeRule());
        RegisterRule(new Rules.NoCopperUnderCrystalRule());
        RegisterRule(new Rules.TraceDirectionConsistencyRule());
        RegisterRule(new Rules.BeadTraceWidthRule());
        RegisterRule(new Rules.SilkscreenComponentMarkingRule());
        RegisterRule(new Rules.ChipPadSolderMaskRule());
        RegisterRule(new Rules.CrystalSmdTypeRule());
        RegisterRule(new Rules.BoardWarpPreventionRule());
        RegisterRule(new Rules.DipBotLeadClearanceRule());
    }

    public void RegisterRule(IDrcRule rule)
    {
        _ruleImplementations[rule.RuleType] = rule;
    }

    /// <summary>
    /// 모든 활성화된 규칙을 실행하고 결과 목록을 반환합니다.
    /// </summary>
    public List<DrcResult> RunAll(DrcContext context, DrcRuleSet ruleSet)
    {
        var results = new List<DrcResult>();

        foreach (var rule in ruleSet.Rules)
        {
            if (!rule.Enabled)
            {
                results.Add(new DrcResult
                {
                    RuleNo = rule.No,
                    Description = rule.Description,
                    Verdict = DrcVerdict.NA,
                    ReviewComment = "규칙 비활성화됨"
                });
                continue;
            }

            if (_ruleImplementations.TryGetValue(rule.RuleType, out var impl))
            {
                try
                {
                    var result = impl.Check(context, rule);
                    result.RuleNo = rule.No;
                    result.Description = rule.Description;
                    results.Add(result);
                }
                catch (Exception ex)
                {
                    results.Add(new DrcResult
                    {
                        RuleNo = rule.No,
                        Description = rule.Description,
                        Verdict = DrcVerdict.NA,
                        ReviewComment = $"검사 오류: {ex.Message}"
                    });
                }
            }
            else
            {
                results.Add(new DrcResult
                {
                    RuleNo = rule.No,
                    Description = rule.Description,
                    Verdict = DrcVerdict.NA,
                    ReviewComment = $"미구현 규칙: {rule.RuleType}"
                });
            }
        }

        return results;
    }

    /// <summary>단일 규칙 실행</summary>
    public DrcResult RunSingle(DrcContext context, DrcRule rule)
    {
        if (_ruleImplementations.TryGetValue(rule.RuleType, out var impl))
        {
            try
            {
                var result = impl.Check(context, rule);
                result.RuleNo = rule.No;
                result.Description = rule.Description;
                return result;
            }
            catch (Exception ex)
            {
                return new DrcResult
                {
                    RuleNo = rule.No,
                    Description = rule.Description,
                    Verdict = DrcVerdict.NA,
                    ReviewComment = $"검사 오류: {ex.Message}"
                };
            }
        }

        return new DrcResult
        {
            RuleNo = rule.No,
            Description = rule.Description,
            Verdict = DrcVerdict.NA,
            ReviewComment = $"미구현 규칙: {rule.RuleType}"
        };
    }

    /// <summary>구현된 규칙 타입 목록</summary>
    public IReadOnlyCollection<string> AvailableRuleTypes => _ruleImplementations.Keys.ToList();
}
