using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-2: 수정소자(Crystal)와 IC 근접 배치 검사.
/// ASC 넷리스트에서 Crystal과 같은 넷에 연결된 IC를 찾아 거리를 측정합니다.
/// 넷 정보가 없으면 가장 가까운 IC와의 거리를 사용합니다.
/// </summary>
public class CrystalIcProximityRule : IDrcRule
{
    public string RuleType => "CrystalIcProximity";

    private static readonly string[] CrystalKeywords = { "XTAL", "CS-", "32.768", "CRYSTAL" };

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double maxDistanceMm = rule.Parameters.GetValueOrDefault("maxDistanceMm", 15.0);

        var crystals = context.AscData.Components.Where(c => IsCrystal(c.PackageName)).ToList();
        if (crystals.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "Crystal 부품 없음" };

        var ics = context.AscData.Components.Where(c => IsIc(c)).ToList();
        if (ics.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "IC 부품 없음" };

        // 넷리스트로 Crystal과 같은 넷에 연결된 IC 찾기
        var compDict = context.AscData.Components.ToDictionary(c => c.RefDes, c => c);
        var crystalRefDes = new HashSet<string>(crystals.Select(c => c.RefDes));

        // Crystal이 연결된 넷 → 같은 넷의 IC RefDes 매핑
        var crystalToConnectedIcs = new Dictionary<string, List<string>>();
        foreach (var sig in context.AscData.Signals)
        {
            var crystalPins = sig.Pins.Where(p => crystalRefDes.Contains(p.RefDes)).ToList();
            if (crystalPins.Count == 0) continue;

            var icPins = sig.Pins.Where(p => !crystalRefDes.Contains(p.RefDes) && compDict.ContainsKey(p.RefDes) && IsIc(compDict[p.RefDes])).ToList();

            foreach (var cp in crystalPins)
            {
                if (!crystalToConnectedIcs.ContainsKey(cp.RefDes))
                    crystalToConnectedIcs[cp.RefDes] = new();
                foreach (var ip in icPins)
                    if (!crystalToConnectedIcs[cp.RefDes].Contains(ip.RefDes))
                        crystalToConnectedIcs[cp.RefDes].Add(ip.RefDes);
            }
        }

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();

        foreach (var crystal in crystals)
        {
            // 넷리스트에서 연결된 IC가 있으면 그 IC와의 거리, 없으면 최근접 IC
            List<AscComponent> targetIcs;
            if (crystalToConnectedIcs.TryGetValue(crystal.RefDes, out var connectedRefs) && connectedRefs.Count > 0)
            {
                targetIcs = connectedRefs.Where(r => compDict.ContainsKey(r)).Select(r => compDict[r]).ToList();
            }
            else
            {
                targetIcs = ics; // 넷 정보 없으면 전체 IC
            }

            double minDist = double.MaxValue;
            string nearestIc = "";
            foreach (var ic in targetIcs)
            {
                double dx = crystal.X - ic.X;
                double dy = crystal.Y - ic.Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < minDist) { minDist = dist; nearestIc = ic.RefDes; }
            }

            bool pass = minDist <= maxDistanceMm;
            string connInfo = crystalToConnectedIcs.ContainsKey(crystal.RefDes) ? " (넷 연결)" : " (최근접)";

            markers.Add(new DrcViolation
            {
                X = (float)crystal.X, Y = (float)crystal.Y,
                Detail = $"{crystal.RefDes} → {nearestIc}{connInfo} {minDist:F1}mm{(pass ? "" : " - 미달")}"
            });

            if (!pass)
                violations.Add(new DrcViolation
                {
                    X = (float)crystal.X, Y = (float)crystal.Y,
                    Detail = $"{crystal.RefDes} → {nearestIc} {minDist:F1}mm > {maxDistanceMm}mm"
                });
        }

        if (violations.Count == 0)
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"Crystal {crystals.Count}개 모두 IC 근접 배치 확인",
                Violations = markers
            };

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"Crystal-IC 근접 배치 미달 {violations.Count}/{crystals.Count}건",
            Violations = violations
        };
    }

    private static bool IsCrystal(string packageName)
    {
        var upper = packageName.ToUpperInvariant();
        return CrystalKeywords.Any(kw => upper.Contains(kw));
    }

    private static bool IsIc(AscComponent comp)
    {
        if (comp.ComponentPrefix is "U" or "IC") return true;
        var upper = comp.PackageName.ToUpperInvariant();
        return upper.Contains("QFP") || upper.Contains("LQFP") || upper.Contains("BGA") ||
               upper.Contains("STM32") || upper.Contains("SOP") || upper.Contains("TSOP") ||
               upper.Contains("SO16") || upper.Contains("SO8");
    }
}
