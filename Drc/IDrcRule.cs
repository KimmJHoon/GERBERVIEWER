using GerberViewer.Models;

namespace GerberViewer.Drc;

/// <summary>
/// DRC 규칙 인터페이스. 각 규칙은 이 인터페이스를 구현합니다.
/// </summary>
public interface IDrcRule
{
    /// <summary>규칙 타입 식별자 (JSON의 ruleType과 매칭)</summary>
    string RuleType { get; }

    /// <summary>규칙 검사 실행</summary>
    DrcResult Check(DrcContext context, DrcRule rule);
}
