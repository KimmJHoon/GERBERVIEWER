using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-4: 보드 외곽 주위 Copper CUT-OFF 검사.
/// </summary>
public class BoardEdgeClearanceRule : IDrcRule
{
    public string RuleType => "BoardEdgeClearance";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        var outline = context.BoardOutline;
        if (outline == null || outline.Primitives.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "보드 외곽선 없음" };

        double minDistance = rule.Parameters.GetValueOrDefault("minDistance", 0.5);
        float minDist = (float)minDistance;

        // 외곽 레이어 전체가 아니라 실제 보드 외곽선의 범위
        var found = context.BoardBounds;
        if (found == null || found.Value.IsEmpty)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "보드 외곽선 바운딩 없음" };
        var boardBounds = found.Value;

        var violations = new List<DrcViolation>();

        foreach (var copperLayer in context.CopperLayers)
        {
            foreach (var prim in copperLayer.Primitives)
            {
                var b = prim.GetBounds();

                // 보드 밖의 타이틀 블록·레일·치수선 등은 동박이 아니므로 제외
                const float edgeTolerance = 0.02f;
                if (b.MidX <= boardBounds.Left + edgeTolerance || b.MidX >= boardBounds.Right - edgeTolerance ||
                    b.MidY <= boardBounds.Top + edgeTolerance || b.MidY >= boardBounds.Bottom - edgeTolerance)
                    continue;

                // 동박 레이어에 같이 출력된 보드 외곽선 자체는 제외
                if (IsOnBoardOutline(prim, boardBounds)) continue;

                // 외곽까지의 거리 (음수면 보드 밖으로 나간 것)
                float closest = Math.Min(
                    Math.Min(b.Left - boardBounds.Left, boardBounds.Right - b.Right),
                    Math.Min(b.Top - boardBounds.Top, boardBounds.Bottom - b.Bottom));

                if (closest < minDist - 0.0005f)
                {
                    violations.Add(new DrcViolation
                    {
                        X = b.MidX, Y = b.MidY,
                        Detail = $"외곽선 거리 {closest:F3}mm < {minDistance}mm"
                    });
                    if (violations.Count >= 50) break;
                }
            }
            if (violations.Count >= 50) break;
        }

        // 통과 시: 보드 4 모서리를 마커로 표시
        var corners = new List<DrcViolation>
        {
            new() { X = boardBounds.Left, Y = boardBounds.Top, Detail = "외곽 좌상단" },
            new() { X = boardBounds.Right, Y = boardBounds.Top, Detail = "외곽 우상단" },
            new() { X = boardBounds.Left, Y = boardBounds.Bottom, Detail = "외곽 좌하단" },
            new() { X = boardBounds.Right, Y = boardBounds.Bottom, Detail = "외곽 우하단" },
        };

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = context.BoardBoundsDetected
                    ? $"보드 외곽 {minDistance}mm CUT-OFF 확인됨 (보드 {boardBounds.Width:F1}×{boardBounds.Height:F1}mm)"
                    : $"보드 외곽선을 가려내지 못해 외곽 레이어 전체 범위({boardBounds.Width:F1}×{boardBounds.Height:F1}mm)로 검사함 - 결과 신뢰 불가",
                Violations = corners
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"외곽 {minDistance}mm 이내 구리 패턴 {violations.Count}건",
            Violations = violations
        };
    }

    /// <summary>
    /// 선·원호의 양 끝점이 모두 보드 외곽 사각형의 변 위에 있으면 외곽선으로 봅니다.
    /// (모서리가 둥근 보드의 코너 원호도 양 끝이 변 위에 있습니다.)
    /// </summary>
    private static bool IsOnBoardOutline(GerberPrimitive prim, SKRect board)
    {
        SKPoint start, end;
        switch (prim)
        {
            case LinePrimitive line: start = line.Start; end = line.End; break;
            case ArcPrimitive arc: start = arc.Start; end = arc.End; break;
            default: return false;
        }
        return IsOnEdge(start, board) && IsOnEdge(end, board);
    }

    private static bool IsOnEdge(SKPoint p, SKRect board)
    {
        const float tolerance = 0.05f;
        bool withinX = p.X >= board.Left - tolerance && p.X <= board.Right + tolerance;
        bool withinY = p.Y >= board.Top - tolerance && p.Y <= board.Bottom + tolerance;
        bool onVertical = Math.Abs(p.X - board.Left) <= tolerance || Math.Abs(p.X - board.Right) <= tolerance;
        bool onHorizontal = Math.Abs(p.Y - board.Top) <= tolerance || Math.Abs(p.Y - board.Bottom) <= tolerance;
        return (onVertical && withinY) || (onHorizontal && withinX);
    }
}
