using GerberViewer.Models;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-25: Crystal SMD 타입 검사.
/// Crystal 부품이 SMD 타입인지 확인합니다 (근처에 드릴 홀이 없으면 SMD).
/// </summary>
public class CrystalSmdTypeRule : IDrcRule
{
    public string RuleType => "CrystalSmdType";

    private static readonly string[] CrystalKeywords = { "XTAL", "CS-", "32.768" };

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double searchRadiusMm = rule.Parameters.GetValueOrDefault("searchRadiusMm", 3.0);
        float searchR = (float)searchRadiusMm;

        var crystals = context.AscData.Components
            .Where(c => IsCrystal(c.PackageName))
            .ToList();

        if (crystals.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "Crystal 부품 없음" };

        var drillLayer = context.DrillLayer;
        var drillHoles = drillLayer?.Primitives.OfType<DrillHolePrimitive>().ToList()
                         ?? new List<DrillHolePrimitive>();

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();

        foreach (var crystal in crystals)
        {
            float cx = (float)crystal.X;
            float cy = (float)crystal.Y;

            // Check if any drill hole is within search radius
            bool hasDrillHole = false;
            foreach (var hole in drillHoles)
            {
                float dx = hole.Center.X - cx;
                float dy = hole.Center.Y - cy;
                if (MathF.Sqrt(dx * dx + dy * dy) <= searchR)
                {
                    hasDrillHole = true;
                    break;
                }
            }

            bool isSmd = !hasDrillHole;

            markers.Add(new DrcViolation
            {
                X = cx, Y = cy,
                Detail = $"{crystal.RefDes} ({crystal.PackageName}) - {(isSmd ? "SMD 타입" : "Through-Hole 타입")}"
            });

            if (!isSmd)
            {
                violations.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{crystal.RefDes} ({crystal.PackageName}) Through-Hole 타입 (SMD 권장)"
                });
            }
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"Crystal {crystals.Count}개 모두 SMD 타입 확인",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"Crystal Through-Hole 타입 {violations.Count}/{crystals.Count}건 (SMD 권장)",
            Violations = violations
        };
    }

    private static bool IsCrystal(string packageName)
    {
        var upper = packageName.ToUpperInvariant();
        foreach (var kw in CrystalKeywords)
            if (upper.Contains(kw)) return true;
        return false;
    }
}
