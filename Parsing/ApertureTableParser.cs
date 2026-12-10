using System.Globalization;
using System.Text.RegularExpressions;
using GerberViewer.Models;

namespace GerberViewer.Parsing;

/// <summary>
/// Reads an aperture list kept in a separate file, as used with RS-274-D
/// Gerber (VeriBest / GerbTool "format00.map"):
///
///   D19  Round     0.0240 0.0240 TH   1     0.0  0     0
///   D70  Rectangle 0.0240 0.1020 TH   1     0.0  0     0
///
/// Sizes are in inches. The result is in mm.
/// </summary>
public static class ApertureTableParser
{
    public static Dictionary<int, ApertureDefinition> Parse(string text)
    {
        var table = new Dictionary<int, ApertureDefinition>();

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            var match = Regex.Match(line, @"^D(\d+)\s+([A-Za-z]+)\s+([\d.]+)(?:\s+([\d.]+))?");
            if (!match.Success) continue;

            var code = int.Parse(match.Groups[1].Value);
            var shapeName = match.Groups[2].Value.ToLowerInvariant();
            var width = ToMm(match.Groups[3].Value);
            var height = match.Groups[4].Success ? ToMm(match.Groups[4].Value) : width;
            if (width <= 0) continue;
            if (height <= 0) height = width;

            ApertureDefinition aperture;
            if (shapeName.StartsWith("rect") || shapeName.StartsWith("sq"))
            {
                aperture = new ApertureDefinition
                {
                    Code = code, Shape = ApertureShape.Rectangle,
                    Parameters = new[] { width, height },
                };
            }
            else if (shapeName.StartsWith("ob") || shapeName.StartsWith("ov"))
            {
                aperture = new ApertureDefinition
                {
                    Code = code, Shape = ApertureShape.Obround,
                    Parameters = new[] { width, height },
                };
            }
            else
            {
                // Round, and anything unknown, is drawn as a circle of the given width
                aperture = new ApertureDefinition
                {
                    Code = code, Shape = ApertureShape.Circle,
                    Parameters = new[] { width },
                };
            }

            table[code] = aperture;
        }

        return table;
    }

    private static float ToMm(string inches) =>
        float.TryParse(inches, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v * 25.4f : 0;
}
