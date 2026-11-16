using System.Globalization;
using System.Text.RegularExpressions;
using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Parsing;

/// <summary>
/// Parses Gerber RS-274X files into drawing primitives.
/// Supports PADS VX output: G54Dnn, MOIN, FSLAX35Y35, implicit D-code repeat.
/// </summary>
public class GerberParser
{
    private readonly Dictionary<int, ApertureDefinition> _apertures = new();
    private ApertureDefinition? _currentAperture;
    private SKPoint _currentPos;
    private InterpolationMode _interpolation = InterpolationMode.Linear;
    private bool _regionMode;
    private SKPath? _regionPath;
    private int _lastOperation; // Track last D01/D02/D03 for implicit repeat

    // Format specification
    private int _intDigits = 2;
    private int _decDigits = 6;
    private bool _leadingZeroSuppression = true;
    private bool _isMetric = true;

    private readonly List<GerberPrimitive> _primitives = new();

    public List<GerberPrimitive> Parse(Stream stream)
    {
        _primitives.Clear();
        _apertures.Clear();
        _currentPos = SKPoint.Empty;
        _currentAperture = null;
        _regionMode = false;
        _interpolation = InterpolationMode.Linear;
        _lastOperation = 0;

        using var reader = new StreamReader(stream);
        var content = reader.ReadToEnd();
        var commands = TokenizeCommands(content);

        foreach (var cmd in commands)
        {
            ProcessCommand(cmd.Trim());
        }

        return new List<GerberPrimitive>(_primitives);
    }

    public List<GerberPrimitive> Parse(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        return Parse(fs);
    }

    private static List<string> TokenizeCommands(string content)
    {
        var commands = new List<string>();
        var inExtended = false;
        var current = new System.Text.StringBuilder();

        for (int i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (c == '%')
            {
                if (inExtended)
                {
                    var cmd = current.ToString().Trim();
                    if (cmd.Length > 0) commands.Add(cmd);
                    current.Clear();
                    inExtended = false;
                }
                else { inExtended = true; current.Clear(); }
                continue;
            }
            if (c == '*')
            {
                var cmd = current.ToString().Trim();
                if (cmd.Length > 0) commands.Add(cmd);
                current.Clear();
                continue;
            }
            if (c is '\r' or '\n') continue;
            current.Append(c);
        }
        return commands;
    }

    private void ProcessCommand(string cmd)
    {
        if (string.IsNullOrEmpty(cmd)) return;

        // Extended commands
        if (cmd.StartsWith("FS")) { ParseFormatSpec(cmd); return; }
        if (cmd.StartsWith("MO")) { _isMetric = cmd.Contains("MM"); return; }
        if (cmd.StartsWith("AD")) { ParseApertureDefinition(cmd); return; }
        if (cmd.StartsWith("LP") || cmd.StartsWith("AM") || cmd.StartsWith("SR") ||
            cmd.StartsWith("IN") || cmd.StartsWith("TF") || cmd.StartsWith("TA") ||
            cmd.StartsWith("TD") || cmd.StartsWith("TO")) return;
        if (cmd.StartsWith("G04")) return;
        if (cmd is "M02" or "M00" or "M01") return;

        // Strip G54 prefix (PADS legacy)
        if (cmd.StartsWith("G54")) cmd = cmd[3..];

        if (cmd == "G36") { StartRegion(); return; }
        if (cmd == "G37") { EndRegion(); return; }
        if (cmd is "G74" or "G75") return;

        ParseCompoundCommand(cmd);
    }

    private void ParseCompoundCommand(string cmd)
    {
        // Extract G-code at start
        var gMatch = Regex.Match(cmd, @"^G(\d{1,2})");
        if (gMatch.Success)
        {
            var gCode = int.Parse(gMatch.Groups[1].Value);
            switch (gCode)
            {
                case 1: _interpolation = InterpolationMode.Linear; break;
                case 2: _interpolation = InterpolationMode.ClockwiseArc; break;
                case 3: _interpolation = InterpolationMode.CounterClockwiseArc; break;
            }
            cmd = cmd[gMatch.Length..];
        }

        if (string.IsNullOrEmpty(cmd)) return;

        // Pure aperture selection: D10, D29, etc.
        var dOnlyMatch = Regex.Match(cmd, @"^D(\d+)$");
        if (dOnlyMatch.Success)
        {
            var dCode = int.Parse(dOnlyMatch.Groups[1].Value);
            if (dCode >= 10) SelectAperture(dCode);
            return;
        }

        // Coordinate data with optional D-code
        if (cmd[0] is 'X' or 'Y' or 'I' or 'D')
            ParseCoordinateData(cmd);
    }

    private void ParseCoordinateData(string cmd)
    {
        float? x = null, y = null, i = null, j = null;
        int operation = -1; // -1 = not specified → use _lastOperation

        var pos = 0;
        while (pos < cmd.Length)
        {
            var c = cmd[pos];
            if (c is 'X' or 'Y' or 'I' or 'J' or 'D')
            {
                pos++;
                var numStart = pos;
                while (pos < cmd.Length && (char.IsDigit(cmd[pos]) || cmd[pos] is '-' or '+'))
                    pos++;

                if (pos > numStart)
                {
                    var numStr = cmd[numStart..pos];
                    switch (c)
                    {
                        case 'X': x = ParseCoordinate(numStr); break;
                        case 'Y': y = ParseCoordinate(numStr); break;
                        case 'I': i = ParseCoordinate(numStr); break;
                        case 'J': j = ParseCoordinate(numStr); break;
                        case 'D':
                            if (int.TryParse(numStr, out var d))
                            {
                                if (d >= 10) SelectAperture(d);
                                else operation = d;
                            }
                            break;
                    }
                }
            }
            else { pos++; }
        }

        // *** KEY FIX: If no D-code specified, repeat last operation ***
        if (operation == -1)
            operation = _lastOperation;
        else
            _lastOperation = operation;

        var newX = x ?? _currentPos.X;
        var newY = y ?? _currentPos.Y;
        var newPos = new SKPoint(newX, newY);

        switch (operation)
        {
            case 1: // D01 - Draw
                if (_regionMode && _regionPath != null)
                {
                    if (_regionPath.PointCount == 0)
                        _regionPath.MoveTo(_currentPos);

                    if (_interpolation == InterpolationMode.Linear)
                    {
                        _regionPath.LineTo(newPos);
                    }
                    else
                    {
                        // Arc in region
                        AddArcToPath(_regionPath, _currentPos, newPos, i ?? 0, j ?? 0);
                    }
                }
                else if (_interpolation == InterpolationMode.Linear)
                {
                    var width = _currentAperture?.Parameters.Length > 0
                        ? _currentAperture.Parameters[0] : 0.254f;
                    if (!_isMetric) { } // already converted in ParseApertureDefinition
                    _primitives.Add(new LinePrimitive
                    {
                        Start = _currentPos, End = newPos, Width = width,
                    });
                }
                else
                {
                    var arcCenter = new SKPoint(_currentPos.X + (i ?? 0), _currentPos.Y + (j ?? 0));
                    var width = _currentAperture?.Parameters.Length > 0
                        ? _currentAperture.Parameters[0] : 0.254f;
                    _primitives.Add(new ArcPrimitive
                    {
                        Start = _currentPos, End = newPos, Center = arcCenter,
                        Width = width,
                        IsClockwise = _interpolation == InterpolationMode.ClockwiseArc,
                    });
                }
                break;

            case 2: // D02 - Move
                if (_regionMode && _regionPath != null)
                    _regionPath.MoveTo(newPos);
                break;

            case 3: // D03 - Flash
                if (_currentAperture != null)
                {
                    _primitives.Add(new FlashPrimitive
                    {
                        Center = newPos, Aperture = _currentAperture,
                    });
                }
                break;
        }

        _currentPos = newPos;
    }

    private void AddArcToPath(SKPath path, SKPoint start, SKPoint end, float ci, float cj)
    {
        // Simple approximation: just draw a line for region arcs
        path.LineTo(end);
    }

    private void ParseFormatSpec(string cmd)
    {
        var match = Regex.Match(cmd, @"FS([LT])([AI])X(\d)(\d)Y(\d)(\d)");
        if (match.Success)
        {
            _leadingZeroSuppression = match.Groups[1].Value == "L";
            _intDigits = int.Parse(match.Groups[3].Value);
            _decDigits = int.Parse(match.Groups[4].Value);
        }
    }

    private void ParseApertureDefinition(string cmd)
    {
        var match = Regex.Match(cmd, @"ADD?(\d+)([CROP])(?:,(.+))?");
        if (!match.Success) return;

        var code = int.Parse(match.Groups[1].Value);
        var shapeChar = match.Groups[2].Value[0];
        var paramStr = match.Groups[3].Success ? match.Groups[3].Value : "";

        var shape = shapeChar switch
        {
            'C' => ApertureShape.Circle,
            'R' => ApertureShape.Rectangle,
            'O' => ApertureShape.Obround,
            'P' => ApertureShape.Polygon,
            _ => ApertureShape.Circle,
        };

        var parameters = paramStr.Length > 0
            ? paramStr.Split('X').Select(s => ParseFloat(s)).ToArray()
            : Array.Empty<float>();

        if (!_isMetric)
            for (int i = 0; i < parameters.Length; i++)
                parameters[i] *= 25.4f;

        _apertures[code] = new ApertureDefinition
        {
            Code = code, Shape = shape, Parameters = parameters,
        };
    }

    private void SelectAperture(int code)
    {
        _apertures.TryGetValue(code, out _currentAperture);
    }

    private void StartRegion()
    {
        _regionMode = true;
        _regionPath = new SKPath();
    }

    private void EndRegion()
    {
        if (_regionPath != null)
        {
            _regionPath.Close();
            _primitives.Add(new RegionPrimitive { Path = _regionPath });
        }
        _regionMode = false;
        _regionPath = null;
    }

    private float ParseCoordinate(string numStr)
    {
        var totalDigits = _intDigits + _decDigits;
        var negative = numStr.StartsWith('-');
        var digits = negative ? numStr[1..] : numStr;

        if (_leadingZeroSuppression)
            digits = digits.PadLeft(totalDigits, '0');
        else
            digits = digits.PadRight(totalDigits, '0');

        if (float.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw))
        {
            var value = raw / (float)Math.Pow(10, _decDigits);
            if (negative) value = -value;
            if (!_isMetric) value *= 25.4f;
            return value;
        }
        return 0;
    }

    private static float ParseFloat(string s) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private enum InterpolationMode { Linear, ClockwiseArc, CounterClockwiseArc }
}
