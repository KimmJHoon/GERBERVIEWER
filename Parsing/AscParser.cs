using System.Text.RegularExpressions;
using GerberViewer.Models;

namespace GerberViewer.Parsing;

/// <summary>
/// PADS VX ASC (PowerPCB) 파일 파서.
/// *PART* 섹션에서 부품 배치 정보를, *SIGNAL* 섹션에서 넷리스트를 추출합니다.
/// </summary>
public partial class AscParser
{
    // PADS BASIC 단위: 1 mil = 38,100 → 1 mm = 1,500,000
    private const double BASIC_UNITS_PER_MM = 38_100.0 / 0.0254;

    /// <summary>
    /// 헤더(!PADS-POWERPCB-Vx-BASIC! 등)로부터 좌표 1단위가 몇 mm인지 구합니다.
    /// BASIC은 UNITS 설정과 무관하게 항상 BASIC 단위이고, MILS/INCHES/METRIC으로
    /// 내보낸 파일은 좌표가 그 단위 그대로 들어 있습니다.
    /// </summary>
    private static double GetMmPerUnit(string header)
    {
        var upper = header.ToUpperInvariant();
        if (upper.Contains("-MILS!")) return 0.0254;
        if (upper.Contains("-INCHES!") || upper.Contains("-INCH!")) return 25.4;
        if (upper.Contains("-METRIC!") || upper.Contains("-MM!")) return 1.0;
        return 1.0 / BASIC_UNITS_PER_MM;
    }

    public AscDesign Parse(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Parse(stream);
    }

    public AscDesign Parse(Stream stream)
    {
        var design = new AscDesign();
        using var reader = new StreamReader(stream);

        var lines = new List<string>();
        string? line;
        while ((line = reader.ReadLine()) != null)
            lines.Add(line);

        // 헤더에서 단위 정보 추출
        if (lines.Count > 0 && lines[0].Contains("PADS-POWERPCB"))
        {
            design.IsMetric = lines[0].Contains("METRIC") ||
                              lines.Any(l => l.TrimStart().StartsWith("UNITS") && l.Contains("1"));
        }

        // UNITS 라인에서 직접 확인
        var unitsLine = lines.FirstOrDefault(l => l.TrimStart().StartsWith("UNITS"));
        if (unitsLine != null)
        {
            var parts = unitsLine.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && int.TryParse(parts[1], out int unitCode))
                design.IsMetric = unitCode == 1; // 1=Metric, 2=Inches, 0=Mils
        }

        // MAXIMUMLAYER 추출
        var maxLayerLine = lines.FirstOrDefault(l => l.TrimStart().StartsWith("MAXIMUMLAYER"));
        if (maxLayerLine != null)
        {
            var parts = maxLayerLine.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && int.TryParse(parts[1], out int maxLayer))
                design.MaxLayer = maxLayer;
        }

        // 섹션 파싱
        ParseParts(lines, design, GetMmPerUnit(lines.Count > 0 ? lines[0] : ""));
        ParseSignals(lines, design);

        return design;
    }

    private void ParseParts(List<string> lines, AscDesign design, double mmPerUnit)
    {
        int startIdx = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].StartsWith("*PART*"))
            {
                startIdx = i + 1;
                break;
            }
        }
        if (startIdx < 0) return;

        for (int i = startIdx; i < lines.Count; i++)
        {
            var line = lines[i];

            // 다음 섹션 시작이면 종료
            if (line.StartsWith("*") && !line.StartsWith("*REMARK*"))
                break;

            // 빈 줄, 주석 건너뛰기
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("*REMARK*"))
                continue;

            // VALUE, Regular, Ref.Des., Part Type 등 부속 라인 건너뛰기
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("VALUE") || trimmed.StartsWith("Regular") ||
                trimmed.StartsWith("Ref.Des") || trimmed.StartsWith("Part Type"))
                continue;

            // 부품 라인 파싱: REFDES PACKAGE X Y ORI GLUE MIRROR ...
            var comp = ParsePartLine(line, mmPerUnit);
            if (comp != null)
                design.Components.Add(comp);
        }
    }

    private static AscComponent? ParsePartLine(string line, double mmPerUnit)
    {
        var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 7) return null;

        // parts[0]=RefDes, parts[1]=Package, parts[2]=X, parts[3]=Y, parts[4]=Ori, parts[5]=Glue/Side, parts[6]=Mirror
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        const System.Globalization.NumberStyles num = System.Globalization.NumberStyles.Float;
        if (!double.TryParse(parts[2], num, inv, out double rawX)) return null;
        if (!double.TryParse(parts[3], num, inv, out double rawY)) return null;
        if (!double.TryParse(parts[4], num, inv, out double ori)) return null;

        double x = rawX * mmPerUnit;
        double y = rawY * mmPerUnit;

        var side = parts[5].Trim().ToUpperInvariant() switch
        {
            "D" => ComponentSide.Bottom,
            _ => ComponentSide.Top // "U" = Upper = Top
        };

        bool mirror = parts[6].Trim().Equals("Y", StringComparison.OrdinalIgnoreCase);

        return new AscComponent
        {
            RefDes = parts[0],
            PackageName = parts[1],
            X = x,
            Y = y,
            Orientation = ori,
            Side = side,
            IsMirrored = mirror
        };
    }

    private void ParseSignals(List<string> lines, AscDesign design)
    {
        // *SIGNAL* 이후의 섹션에서 넷 이름과 핀 참조 추출
        // 형식: *SIGNAL* NET_NAME flags count ; (comment)
        //        REFDES.PIN REFDES.PIN ...
        int i = 0;
        while (i < lines.Count)
        {
            if (lines[i].StartsWith("*SIGNAL*"))
            {
                var sigLine = lines[i];
                var sigParts = sigLine.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (sigParts.Length >= 2)
                {
                    var signal = new AscSignal { Name = sigParts[1] };

                    // 이후 줄에서 핀 참조 파싱 (다음 *SIGNAL* 또는 다른 섹션 전까지)
                    i++;
                    while (i < lines.Count && !lines[i].StartsWith("*"))
                    {
                        var pinLine = lines[i].Trim();
                        if (!string.IsNullOrWhiteSpace(pinLine))
                        {
                            var pinParts = pinLine.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                            foreach (var pin in pinParts)
                            {
                                if (pin.Contains('.'))
                                {
                                    var dotParts = pin.Split('.');
                                    signal.Pins.Add(new AscPinRef
                                    {
                                        RefDes = dotParts[0],
                                        PinNumber = dotParts[1]
                                    });
                                }
                            }
                        }
                        i++;
                    }

                    design.Signals.Add(signal);
                    continue; // i는 이미 다음 줄을 가리킴
                }
            }
            i++;
        }
    }
}
