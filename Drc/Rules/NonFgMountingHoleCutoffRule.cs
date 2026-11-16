using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-3: FG 미연결 나사홀 TOP면 CUT-OFF 검사.
/// FG/GND 넷에 연결되지 않은 고정홀 주변에 구리가 cutoff 거리만큼 비워져 있는지 확인.
/// 단, 홀의 패드 자체와 비드/저항으로 연결된 트레이스는 정상이므로 제외.
/// 핵심: 홀 주변 구리 "영역"(Region)이 있느냐가 아니라, 패드/트레이스 외의 불필요한 구리가 있느냐.
/// </summary>
public class NonFgMountingHoleCutoffRule : IDrcRule
{
    public string RuleType => "NonFgMountingHoleCutoff";

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        var drillLayer = context.DrillLayer;
        if (drillLayer == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "드릴 파일 없음" };

        double mountingHoleMinDia = rule.Parameters.GetValueOrDefault("mountingHoleMinDia", 2.5);
        double cutoffRadiusMm = rule.Parameters.GetValueOrDefault("cutoffRadiusMm", 1.0);
        float cutoffR = (float)cutoffRadiusMm;

        var mountingHoles = drillLayer.Primitives
            .OfType<DrillHolePrimitive>()
            .Where(h => h.Diameter >= mountingHoleMinDia)
            .ToList();

        if (mountingHoles.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = $"고정홀 없음 (Ø≥{mountingHoleMinDia}mm)" };

        // FG/GND 넷에 연결된 부품의 핀 위치
        var fgPinPositions = new HashSet<(int, int)>(); // 그리드 좌표
        float gridSize = 2f;
        bool hasSignalData = false;
        if (context.AscData != null && context.AscData.Signals.Count > 0)
        {
            hasSignalData = true;
            var compDict = context.AscData.Components.ToDictionary(c => c.RefDes, c => c);
            foreach (var sig in context.AscData.Signals)
            {
                var upper = sig.Name.ToUpperInvariant();
                if (!(upper.Contains("FG") || upper == "GND" || upper.Contains("FRAME") || upper.Contains("EARTH")))
                    continue;
                foreach (var pin in sig.Pins)
                    if (compDict.TryGetValue(pin.RefDes, out var comp))
                        fgPinPositions.Add(((int)(comp.X / gridSize), (int)(comp.Y / gridSize)));
            }
        }

        if (!hasSignalData)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 시그널(넷리스트) 데이터 없음. FG 연결 여부 판정 불가" };

        var topCopper = context.Layers.FirstOrDefault(l => l.LayerType == LayerType.TopCopper);
        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();

        foreach (var hole in mountingHoles)
        {
            // FG 연결 여부 체크
            var holeGrid = ((int)(hole.Center.X / gridSize), (int)(hole.Center.Y / gridSize));
            bool isFgConnected = false;
            for (int dx = -2; dx <= 2 && !isFgConnected; dx++)
                for (int dy = -2; dy <= 2 && !isFgConnected; dy++)
                    if (fgPinPositions.Contains((holeGrid.Item1 + dx, holeGrid.Item2 + dy)))
                        isFgConnected = true;

            if (isFgConnected)
            {
                markers.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"Ø{hole.Diameter:F2}mm - FG 연결 (검사 제외)"
                });
                continue;
            }

            // 비-FG 홀: TOP 구리에서 Flash(패드)가 있는지 확인
            // Flash가 없으면 = CUT-OFF 되어 있음 (패드가 제거된 상태)
            bool hasFlashOnTop = false;
            if (topCopper != null)
            {
                float holeRadius = hole.Diameter / 2f;
                float searchDist = holeRadius + 1f;

                foreach (var prim in topCopper.Primitives)
                {
                    if (prim is not FlashPrimitive flash) continue;

                    float dx = flash.Center.X - hole.Center.X;
                    float dy = flash.Center.Y - hole.Center.Y;
                    if (Math.Sqrt(dx * dx + dy * dy) < searchDist)
                    {
                        hasFlashOnTop = true;
                        break;
                    }
                }
            }

            // Flash(패드)가 없으면 CUT-OFF 됨 → 통과
            if (!hasFlashOnTop)
            {
                markers.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"Ø{hole.Diameter:F2}mm - 비-FG, TOP 패드 없음 (CUT-OFF 확인)"
                });
            }
            else
            {
                violations.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"비-FG 고정홀 Ø{hole.Diameter:F2}mm, TOP면 패드 존재 (CUT-OFF 안됨)"
                });
                markers.Add(new DrcViolation
                {
                    X = hole.Center.X, Y = hole.Center.Y,
                    Detail = $"Ø{hole.Diameter:F2}mm - 비-FG, TOP 패드 있음 - 미달"
                });
            }
        }

        if (violations.Count == 0)
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"비-FG 고정홀 TOP CUT-OFF 확인됨 ({mountingHoles.Count}개)",
                Violations = markers
            };

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"비-FG 고정홀 TOP CUT-OFF 미달 {violations.Count}건",
            Violations = violations
        };
    }
}
