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

        var boardBounds = outline.Bounds;
        if (boardBounds.IsEmpty)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "보드 외곽선 바운딩 없음" };

        // 외곽선 안쪽 영역
        var innerBounds = new SKRect(
            boardBounds.Left + minDist, boardBounds.Top + minDist,
            boardBounds.Right - minDist, boardBounds.Bottom - minDist);

        var violations = new List<DrcViolation>();

        foreach (var copperLayer in context.CopperLayers)
        {
            foreach (var prim in copperLayer.Primitives)
            {
                var b = prim.GetBounds();

                bool tooCloseLeft = b.Left < innerBounds.Left && b.Left > boardBounds.Left - 1;
                bool tooCloseRight = b.Right > innerBounds.Right && b.Right < boardBounds.Right + 1;
                bool tooCloseTop = b.Top < innerBounds.Top && b.Top > boardBounds.Top - 1;
                bool tooCloseBottom = b.Bottom > innerBounds.Bottom && b.Bottom < boardBounds.Bottom + 1;

                if (tooCloseLeft || tooCloseRight || tooCloseTop || tooCloseBottom)
                {
                    float distLeft = Math.Abs(b.Left - boardBounds.Left);
                    float distRight = Math.Abs(boardBounds.Right - b.Right);
                    float distTop = Math.Abs(b.Top - boardBounds.Top);
                    float distBottom = Math.Abs(boardBounds.Bottom - b.Bottom);
                    float closest = Math.Min(Math.Min(distLeft, distRight), Math.Min(distTop, distBottom));

                    if (closest < minDist)
                    {
                        violations.Add(new DrcViolation
                        {
                            X = b.MidX, Y = b.MidY,
                            Detail = $"외곽선 거리 {closest:F3}mm < {minDistance}mm"
                        });
                        if (violations.Count >= 50) break;
                    }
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
                ReviewComment = $"보드 외곽 {minDistance}mm CUT-OFF 확인됨",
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
}
