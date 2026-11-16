using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-17: 배선 방향 일관성 검사.
/// 각 구리 레이어에서 트레이스의 주요 방향(수평/수직/대각선)의 비율이
/// minDominantRatio 이상인지 확인합니다.
/// </summary>
public class TraceDirectionConsistencyRule : IDrcRule
{
    public string RuleType => "TraceDirectionConsistency";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        double minDominantRatio = rule.Parameters.GetValueOrDefault("minDominantRatio", 0.6);

        var copperLayers = context.CopperLayers.ToList();
        if (copperLayers.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "구리 레이어 없음" };

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();

        // Board center for markers
        var outline = context.BoardOutline;
        float boardCenterX = 0, boardCenterY = 0;
        if (outline != null && !outline.Bounds.IsEmpty)
        {
            boardCenterX = outline.Bounds.MidX;
            boardCenterY = outline.Bounds.MidY;
        }

        foreach (var layer in copperLayers)
        {
            var lines = layer.Primitives.OfType<LinePrimitive>().ToList();
            if (lines.Count < 10) continue; // Too few lines to analyze

            // Categorize directions: 0=horizontal, 1=vertical, 2=diagonal45, 3=diagonal135, 4=other
            int[] directionCounts = new int[5];
            const float angleTolerance = 15f; // degrees

            foreach (var line in lines)
            {
                float dx = line.End.X - line.Start.X;
                float dy = line.End.Y - line.Start.Y;
                float angle = MathF.Atan2(MathF.Abs(dy), MathF.Abs(dx)) * 180f / MathF.PI;

                if (angle <= angleTolerance || angle >= 90 - angleTolerance)
                {
                    if (angle <= angleTolerance)
                        directionCounts[0]++; // horizontal
                    else
                        directionCounts[1]++; // vertical
                }
                else if (MathF.Abs(angle - 45) <= angleTolerance)
                {
                    directionCounts[2]++; // 45 degree diagonal
                }
                else
                {
                    directionCounts[4]++; // other
                }
            }

            int total = lines.Count;
            int maxCount = directionCounts.Max();
            double dominantRatio = (double)maxCount / total;
            int dominantIdx = Array.IndexOf(directionCounts, maxCount);
            string[] dirNames = { "수평", "수직", "45° 대각선", "135° 대각선", "기타" };

            bool pass = dominantRatio >= minDominantRatio;

            markers.Add(new DrcViolation
            {
                X = boardCenterX, Y = boardCenterY,
                Detail = $"{layer.DisplayName}: 주요 방향 {dirNames[dominantIdx]} {dominantRatio:P0}{(pass ? " - 통과" : " - 미달")}"
            });

            if (!pass)
            {
                violations.Add(new DrcViolation
                {
                    X = boardCenterX, Y = boardCenterY,
                    Detail = $"{layer.DisplayName}: 주요 방향 비율 {dominantRatio:P0} < {minDominantRatio:P0}"
                });
            }
        }

        if (markers.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = "분석 가능한 트레이스 없음"
            };
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"배선 방향 일관성 확인됨 (기준 {minDominantRatio:P0})",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"배선 방향 일관성 미달 {violations.Count}개 레이어",
            Violations = violations
        };
    }
}
