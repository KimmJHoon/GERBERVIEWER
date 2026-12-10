using System.Globalization;
using System.Text.RegularExpressions;
using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Parsing;

/// <summary>
/// Parses Excellon drill files (.drl).
/// Handles PADS header and headerless formats.
/// </summary>
public class DrillParser
{
    private readonly Dictionary<int, float> _tools = new();
    private int _currentTool;
    private bool _isMetric = true;

    private int _intDigits = 2;
    private int _decDigits = 4;
    private bool _leadingZeros;
    private bool _formatDeclared;
    private float _lastX, _lastY;

    /// <summary>
    /// Hint: is Gerber metric? Used when drill has no unit declaration.
    /// </summary>
    public bool GerberIsMetric { get; set; } = true;

    public List<GerberPrimitive> Parse(Stream stream)
    {
        var primitives = new List<GerberPrimitive>();
        _tools.Clear();
        _currentTool = 0;
        _leadingZeros = false;
        _formatDeclared = false;
        _lastX = 0;
        _lastY = 0;

        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        string? line;
        while ((line = reader.ReadLine()) != null)
            lines.Add(line.Trim());

        // The unit may be stated after the tool list (M72 in the body), but
        // tool diameters need it, so look for it first.
        foreach (var l in lines)
        {
            if (l == "M72" || l.StartsWith("INCH")) { _isMetric = false; break; }
            if (l == "M71" || l.StartsWith("METRIC")) { _isMetric = true; break; }
        }

        // Detect header
        bool hasM48 = lines.Any(l => l == "M48");
        bool inHeader = hasM48;
        // pastPercent removed (unused)

        foreach (var l in lines)
        {
            if (string.IsNullOrEmpty(l)) continue;

            // Comments with format info
            if (l.StartsWith(";"))
            {
                var fmtMatch = Regex.Match(l, @"FILE_FORMAT=(\d):(\d)");
                if (fmtMatch.Success)
                {
                    _intDigits = int.Parse(fmtMatch.Groups[1].Value);
                    _decDigits = int.Parse(fmtMatch.Groups[2].Value);
                    _formatDeclared = true;
                }
                continue;
            }

            if (l == "M48") { inHeader = true; continue; }
            if (l == "%") { inHeader = false; continue; }
            if (l is "M30" or "M00") break;

            if (inHeader)
            {
                ParseHeaderLine(l);
                continue;
            }

            // Body
            if (l is "M72") { _isMetric = false; continue; }
            if (l is "M71") { _isMetric = true; continue; }
            if (l.StartsWith("G")) continue;

            // Tool selection/definition
            if (l.StartsWith("T"))
            {
                var tMatch = Regex.Match(l, @"^T(\d+)");
                if (tMatch.Success)
                    _currentTool = int.Parse(tMatch.Groups[1].Value);
                ParseToolDefinition(l);
                continue;
            }

            // Drill hits
            if (l.StartsWith("X") || l.StartsWith("Y"))
            {
                // If we never got unit/format info, detect from coordinate pattern
                if (!_formatDeclared && !hasM48)
                    AutoDetectFormat(lines);

                ParseDrillHit(l, primitives);
            }
        }

        return primitives;
    }

    public List<GerberPrimitive> Parse(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        return Parse(fs);
    }

    /// <summary>
    /// Auto-detect format for headerless drill files by comparing
    /// drill coordinate range with a rough expected board size.
    /// </summary>
    private void AutoDetectFormat(List<string> lines)
    {
        _formatDeclared = true;

        var values = new List<long>();
        foreach (var l in lines)
        {
            foreach (Match m in Regex.Matches(l, @"[XY](\d+)"))
            {
                if (long.TryParse(m.Groups[1].Value, out var v))
                    values.Add(v);
            }
            if (values.Count > 50) break;
        }

        if (values.Count == 0) return;

        _isMetric = GerberIsMetric;
        var maxVal = values.Max();

        if (_isMetric)
        {
            // Try different formats and see which gives a reasonable board size (10~1000mm)
            // 3:3 → val/1000 mm, 2:4 → val/10000 mm, 3:4 → val/10000 mm
            var mm_33 = maxVal / 1000.0;
            var mm_24 = maxVal / 10000.0;
            var mm_34 = maxVal / 10000.0;
            var mm_35 = maxVal / 100000.0;

            // Pick the format that gives a size in reasonable PCB range (10~2000mm)
            if (mm_35 >= 10 && mm_35 <= 2000) { _intDigits = 3; _decDigits = 5; }
            else if (mm_33 >= 10 && mm_33 <= 2000) { _intDigits = 3; _decDigits = 3; }
            else if (mm_24 >= 10 && mm_24 <= 2000) { _intDigits = 2; _decDigits = 4; }
            else { _intDigits = 3; _decDigits = 3; } // default for metric
        }
        else
        {
            // Inch: try 2:4 → val/10000 inch → ×25.4 mm
            var mm_24 = maxVal / 10000.0 * 25.4;
            var mm_25 = maxVal / 100000.0 * 25.4;

            if (mm_25 >= 10 && mm_25 <= 2000) { _intDigits = 2; _decDigits = 5; }
            else { _intDigits = 2; _decDigits = 4; }
        }
    }

    private void ParseHeaderLine(string line)
    {
        if (line.StartsWith("METRIC") || line.StartsWith("INCH"))
        {
            _isMetric = line.StartsWith("METRIC");
            _leadingZeros = line.Contains("LZ");
            return;
        }
        if (line == "M71") { _isMetric = true; return; }
        if (line == "M72") { _isMetric = false; return; }

        ParseToolDefinition(line);
    }

    private void ParseToolDefinition(string line)
    {
        // Feed/speed and similar fields may sit between the tool number and
        // its diameter: T01F00S00C0.0394
        var match = Regex.Match(line, @"T(\d+)(?:[A-BD-Z][\d.+-]*)*C([.\d]+)");
        if (match.Success)
        {
            var toolNum = int.Parse(match.Groups[1].Value);
            var diameter = float.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            // Convert inch to mm if not metric
            if (!_isMetric)
                diameter *= 25.4f;
            _tools[toolNum] = diameter;
        }
    }

    private void ParseDrillHit(string line, List<GerberPrimitive> primitives)
    {
        // Slot: "X..Y..G85X..Y.." runs from the first point to the second.
        var slotIndex = line.IndexOf("G85", StringComparison.Ordinal);
        if (slotIndex > 0)
        {
            var start = ReadPoint(line[..slotIndex]);
            var end = ReadPoint(line[(slotIndex + 3)..]);
            if (_tools.TryGetValue(_currentTool, out var slotWidth))
            {
                primitives.Add(new DrillHolePrimitive
                {
                    Center = start, SlotEnd = end, Diameter = slotWidth,
                });
            }
            return;
        }

        var xMatch = Regex.Match(line, @"X([+-]?[\d.]+)");
        var yMatch = Regex.Match(line, @"Y([+-]?[\d.]+)");

        if (xMatch.Success || yMatch.Success)
        {
            // A coordinate left out keeps its previous value (Excellon is modal).
            var x = xMatch.Success ? ParseCoordinate(xMatch.Groups[1].Value) : _lastX;
            var y = yMatch.Success ? ParseCoordinate(yMatch.Groups[1].Value) : _lastY;
            _lastX = x;
            _lastY = y;

            if (_tools.TryGetValue(_currentTool, out var diameter))
            {
                primitives.Add(new DrillHolePrimitive
                {
                    Center = new SKPoint(x, y),
                    Diameter = diameter,
                });
            }
        }
    }

    /// <summary>
    /// Read one X/Y pair; a coordinate left out keeps its previous value.
    /// </summary>
    private SKPoint ReadPoint(string text)
    {
        var xMatch = Regex.Match(text, @"X([+-]?[\d.]+)");
        var yMatch = Regex.Match(text, @"Y([+-]?[\d.]+)");
        if (xMatch.Success) _lastX = ParseCoordinate(xMatch.Groups[1].Value);
        if (yMatch.Success) _lastY = ParseCoordinate(yMatch.Groups[1].Value);
        return new SKPoint(_lastX, _lastY);
    }

    private float ParseCoordinate(string value)
    {
        if (value.Contains('.'))
        {
            var result = float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (!_isMetric) result *= 25.4f;
            return result;
        }

        var negative = value.StartsWith('-');
        var digits = negative ? value[1..] : value;
        var totalDigits = _intDigits + _decDigits;

        if (_leadingZeros)
            digits = digits.PadRight(totalDigits, '0');
        else
            digits = digits.PadLeft(totalDigits, '0');

        var rawValue = float.Parse(digits, CultureInfo.InvariantCulture) / (float)Math.Pow(10, _decDigits);
        if (negative) rawValue = -rawValue;
        if (!_isMetric) rawValue *= 25.4f;

        return rawValue;
    }
}
