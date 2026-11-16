using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-8: 커넥터 1번 핀 마킹 검사.
/// 커넥터 부품 위치 주변에 실크스크린 프리미티브가 있는지 확인.
/// 검사 기준: 커넥터 바운딩 박스 영역 내에 실크가 있으면 통과.
/// (실크 라인은 커넥터 전체를 감싸므로 부품 영역 전체를 검사)
/// </summary>
public class ConnectorPin1MarkingRule : IDrcRule
{
    public string RuleType => "ConnectorPin1Marking";

    private static readonly string[] ConnectorPackageKeywords = { "SMW", "CON", "HEADER", "SIP", "PIN" };

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        // 커넥터 검색 범위: 부품 주변 영역 전체 (패키지에 따라 크기가 다름)
        double defaultSearchRadius = rule.Parameters.GetValueOrDefault("searchRadiusMm", 5.0);

        var connectors = context.AscData.Components.Where(c => IsConnector(c)).ToList();
        if (connectors.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "커넥터 부품 없음" };

        var topSilk = context.TopSilkscreen;
        var botSilk = context.BottomSilkscreen;

        if (topSilk == null && botSilk == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "실크스크린 레이어 없음" };

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();
        int naCount = 0;

        foreach (var conn in connectors)
        {
            float cx = (float)conn.X;
            float cy = (float)conn.Y;

            // 커넥터 핀 수 추정 → 검색 범위 결정 (핀 많으면 넓게)
            float searchR = EstimateConnectorRadius(conn.PackageName, (float)defaultSearchRadius);

            var silk = conn.Side == ComponentSide.Top ? topSilk : botSilk;

            if (silk == null || silk.Primitives.Count == 0)
            {
                naCount++;
                markers.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{conn.RefDes} ({conn.PackageName}) 실크스크린 레이어 없음 (N/A)"
                });
                continue;
            }

            int silkCount = 0;

            foreach (var prim in silk.Primitives)
            {
                var pb = prim.GetBounds();
                // 바운딩박스가 검색 영역과 겹치면 해당 실크가 커넥터 근처에 있음
                if (pb.Right < cx - searchR || pb.Left > cx + searchR) continue;
                if (pb.Bottom < cy - searchR || pb.Top > cy + searchR) continue;
                silkCount++;
                if (silkCount >= 3) break; // 충분한 실크 확인
            }

            bool hasMarking = silkCount >= 1;

            markers.Add(new DrcViolation
            {
                X = cx, Y = cy,
                Detail = $"{conn.RefDes} ({conn.PackageName}) 실크 {silkCount}개{(hasMarking ? "" : " - 누락")}"
            });

            if (!hasMarking)
                violations.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{conn.RefDes} ({conn.PackageName}) 실크 마킹 없음"
                });
        }

        if (naCount == connectors.Count)
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = "실크스크린 레이어 없음",
                Violations = markers
            };

        if (violations.Count == 0)
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"커넥터 {connectors.Count}개 모두 실크 마킹 확인됨",
                Violations = markers
            };

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"커넥터 핀 마킹 누락 {violations.Count}/{connectors.Count}건",
            Violations = violations
        };
    }

    private static bool IsConnector(AscComponent comp)
    {
        var prefix = comp.ComponentPrefix.ToUpperInvariant();
        if (prefix is "J" or "CN" or "P" or "CON") return true;

        var upper = comp.PackageName.ToUpperInvariant();
        return ConnectorPackageKeywords.Any(kw => upper.Contains(kw));
    }

    /// <summary>패키지명에서 핀 수를 추정하여 검색 반경 결정</summary>
    private static float EstimateConnectorRadius(string packageName, float defaultRadius)
    {
        // SMW200-12C → 12핀 → 큰 커넥터
        var upper = packageName.ToUpperInvariant();
        // 숫자+P 패턴에서 핀 수 추출
        for (int i = 0; i < upper.Length - 1; i++)
        {
            if (char.IsDigit(upper[i]) && (upper[i + 1] == 'P' || upper[i + 1] == 'C'))
            {
                int start = i;
                while (start > 0 && char.IsDigit(upper[start - 1])) start--;
                if (int.TryParse(upper[start..(i + 1)], out int pinCount))
                {
                    // 핀 수에 비례하여 검색 반경 (2.54mm 피치 기준)
                    return Math.Max(defaultRadius, pinCount * 1.27f);
                }
            }
        }
        return defaultRadius;
    }
}
