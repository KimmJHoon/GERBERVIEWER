using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-31: 보드 휨 방지 검사.
/// 대형 보드(크기 > boardSizeThresholdMm)에 최소 minHoles개의 고정홀이
/// 보드에 고르게 분포되어 있는지 확인합니다.
/// </summary>
public class BoardWarpPreventionRule : IDrcRule
{
    public string RuleType => "BoardWarpPrevention";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        var outline = context.BoardOutline;
        if (outline == null || outline.Bounds.IsEmpty)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "보드 외곽선 없음" };

        var drillLayer = context.DrillLayer;
        if (drillLayer == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 파일 없음" };

        double boardSizeThresholdMm = rule.Parameters.GetValueOrDefault("boardSizeThresholdMm", 180.0);
        int minHoles = (int)rule.Parameters.GetValueOrDefault("minHoles", 4);
        double mountingHoleMinDia = rule.Parameters.GetValueOrDefault("mountingHoleMinDia", 2.5);

        // 외곽 레이어 전체가 아니라 실제 보드 외곽선의 범위
        var boardBounds = context.BoardBounds ?? outline.Bounds;
        float width = boardBounds.Width;
        float height = boardBounds.Height;

        // Check if board is large enough to require warp prevention
        if (width < boardSizeThresholdMm && height < boardSizeThresholdMm)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = $"보드 크기 {width:F1}×{height:F1}mm, 기준 {boardSizeThresholdMm}mm 미만 (검사 불필요)",
                Violations = new List<DrcViolation>
                {
                    new() { X = boardBounds.MidX, Y = boardBounds.MidY, Detail = $"보드 크기 {width:F1}×{height:F1}mm" }
                }
            };
        }

        var mountingHoles = drillLayer.Primitives
            .OfType<DrillHolePrimitive>()
            .Where(h => h.Diameter >= mountingHoleMinDia)
            // 패널 레일의 tooling 홀처럼 보드 밖에 있는 홀은 고정홀이 아님
            .Where(h => !context.BoardBoundsDetected || boardBounds.Contains(h.Center))
            .ToList();

        var markers = mountingHoles.Select(h => new DrcViolation
        {
            X = h.Center.X, Y = h.Center.Y,
            Detail = $"고정홀 Ø{h.Diameter:F2}mm"
        }).ToList();

        // Check minimum count
        if (mountingHoles.Count < minHoles)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.N,
                ReviewComment = $"대형 보드 ({width:F1}×{height:F1}mm) 고정홀 {mountingHoles.Count}개 < 최소 {minHoles}개",
                Violations = markers
            };
        }

        // Check distribution: holes should not all be within half the board
        float boardMidX = boardBounds.MidX;
        float boardMidY = boardBounds.MidY;

        bool allInLeftHalf = mountingHoles.All(h => h.Center.X < boardMidX);
        bool allInRightHalf = mountingHoles.All(h => h.Center.X >= boardMidX);
        bool allInTopHalf = mountingHoles.All(h => h.Center.Y < boardMidY);
        bool allInBottomHalf = mountingHoles.All(h => h.Center.Y >= boardMidY);

        bool poorDistribution = allInLeftHalf || allInRightHalf || allInTopHalf || allInBottomHalf;

        if (poorDistribution)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.N,
                ReviewComment = $"대형 보드 ({width:F1}×{height:F1}mm) 고정홀 {mountingHoles.Count}개가 한쪽에 편중",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.Y,
            ReviewComment = $"대형 보드 ({width:F1}×{height:F1}mm) 고정홀 {mountingHoles.Count}개 고르게 분포 확인",
            Violations = markers
        };
    }
}
