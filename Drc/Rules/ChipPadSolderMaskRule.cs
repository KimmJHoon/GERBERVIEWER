using GerberViewer.Models;
using System.Text.RegularExpressions;

namespace GerberViewer.Drc.Rules;

/// <summary>
/// 7-24: 칩 부품 솔더마스크 개구부 검사.
/// 칩 부품(1608C, 2012R, 1005C 등) 위치에 솔더마스크 개구부가 있는지 확인합니다.
/// </summary>
public class ChipPadSolderMaskRule : IDrcRule
{
    public string RuleType => "ChipPadSolderMask";

    // Chip package pattern: numeric sizes followed by C or R suffix
    private static readonly Regex ChipPackageRegex = new(
        @"^(1608|2012|1005|0603|3216|0402|0805|1206|2010|2512)[CR]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public DrcResult Check(DrcContext context, DrcRule rule)
    {
        if (context.AscData == null || context.AscData.Components.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "ASC 부품 데이터 없음" };

        double searchRadiusMm = rule.Parameters.GetValueOrDefault("searchRadiusMm", 2.0);
        float searchR = (float)searchRadiusMm;

        var topSoldermask = context.Layers.FirstOrDefault(l => l.LayerType == LayerType.TopSoldermask);
        var botSoldermask = context.Layers.FirstOrDefault(l => l.LayerType == LayerType.BottomSoldermask);

        if (topSoldermask == null && botSoldermask == null)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "솔더마스크 레이어 없음" };

        var chips = context.AscData.Components
            .Where(c => ChipPackageRegex.IsMatch(c.PackageName))
            .ToList();

        if (chips.Count == 0)
            return new DrcResult { Verdict = DrcVerdict.NA, ReviewComment = "칩 부품 없음" };

        var violations = new List<DrcViolation>();
        var markers = new List<DrcViolation>();
        int count = 0;

        int naCount = 0;

        foreach (var chip in chips)
        {
            if (count >= 100) break;

            float cx = (float)chip.X;
            float cy = (float)chip.Y;

            var sm = chip.Side == ComponentSide.Top ? topSoldermask : botSoldermask;

            // 해당 면의 솔더마스크 레이어가 없으면 판정 불가
            if (sm == null)
            {
                naCount++;
                markers.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{chip.RefDes} ({chip.PackageName}) 솔더마스크 레이어 없음 (N/A)"
                });
                count++;
                continue;
            }

            bool hasSolderMask = false;

            foreach (var prim in sm.Primitives)
            {
                if (prim is RegionPrimitive) continue;

                var pb = prim.GetBounds();
                if (pb.Right < cx - searchR || pb.Left > cx + searchR) continue;
                if (pb.Bottom < cy - searchR || pb.Top > cy + searchR) continue;

                hasSolderMask = true;
                break;
            }

            markers.Add(new DrcViolation
            {
                X = cx, Y = cy,
                Detail = $"{chip.RefDes} ({chip.PackageName}){(hasSolderMask ? " - SM 있음" : " - SM 없음")}"
            });

            if (!hasSolderMask)
            {
                violations.Add(new DrcViolation
                {
                    X = cx, Y = cy,
                    Detail = $"{chip.RefDes} ({chip.PackageName}) 솔더마스크 개구부 없음"
                });
            }

            count++;
        }

        if (naCount == count)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.NA,
                ReviewComment = "솔더마스크 레이어 없음",
                Violations = markers
            };
        }

        if (violations.Count == 0)
        {
            return new DrcResult
            {
                Verdict = DrcVerdict.Y,
                ReviewComment = $"칩 부품 {count}개 솔더마스크 확인됨",
                Violations = markers
            };
        }

        return new DrcResult
        {
            Verdict = DrcVerdict.N,
            ReviewComment = $"칩 부품 솔더마스크 누락 {violations.Count}/{count}건",
            Violations = violations
        };
    }
}
