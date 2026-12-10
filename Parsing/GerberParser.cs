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
    private readonly Dictionary<string, ApertureMacro> _macros = new();
    private ApertureDefinition? _currentAperture;
    private SKPoint _currentPos;
    private InterpolationMode _interpolation = InterpolationMode.Linear;
    private bool _regionMode;
    private bool _multiQuadrant = true; // G75 (default) vs G74 single-quadrant
    private bool _clearPolarity;        // %LPC
    private SKPath? _regionPath;
    private int _lastOperation; // Track last D01/D02/D03 for implicit repeat

    // Format specification
    private int _intDigits = 2;
    private int _decDigits = 6;
    private bool _leadingZeroSuppression = true;
    private bool _isMetric = true;

    private readonly List<GerberPrimitive> _primitives = new();

    /// <summary>
    /// Apertures from a separate aperture list, in mm. Used only for files
    /// that define none themselves (RS-274-D).
    /// </summary>
    public IReadOnlyDictionary<int, ApertureDefinition>? ExternalApertures { get; set; }

    public List<GerberPrimitive> Parse(Stream stream)
    {
        _primitives.Clear();
        _apertures.Clear();
        _macros.Clear();
        _currentPos = SKPoint.Empty;
        _currentAperture = null;
        _regionMode = false;
        _multiQuadrant = true;
        _clearPolarity = false;
        _interpolation = InterpolationMode.Linear;
        _lastOperation = 0;

        using var reader = new StreamReader(stream);
        var content = reader.ReadToEnd();

        // RS-274-D: no format, unit or aperture definitions in the file.
        // Old CAD output of this kind is inch 2.4 with leading zeros dropped
        // and single-quadrant arcs; apertures come from a separate list.
        if (!content.Contains("%FS") && !content.Contains("%AD"))
        {
            _intDigits = 2;
            _decDigits = 4;
            _leadingZeroSuppression = true;
            _isMetric = false;
            _multiQuadrant = false;
            if (ExternalApertures != null)
            {
                foreach (var (code, aperture) in ExternalApertures)
                    _apertures[code] = aperture;
            }
        }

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

    /// <summary>
    /// Split the file into commands. Extended commands (between % signs) are
    /// returned with a leading '%'. An aperture macro (%AM...%) is kept as one
    /// command with its '*' separators, because its body lines only make
    /// sense together.
    /// </summary>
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
                    var block = current.ToString().Trim();
                    if (block.StartsWith("AM"))
                    {
                        commands.Add("%" + block);
                    }
                    else
                    {
                        foreach (var part in block.Split('*'))
                        {
                            var cmd = part.Trim();
                            if (cmd.Length > 0) commands.Add("%" + cmd);
                        }
                    }
                    inExtended = false;
                }
                else { inExtended = true; }
                current.Clear();
                continue;
            }
            if (c is '\r' or '\n') continue;
            if (c == '*' && !inExtended)
            {
                var cmd = current.ToString().Trim();
                if (cmd.Length > 0) commands.Add(cmd);
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        return commands;
    }

    private void ProcessCommand(string cmd)
    {
        if (string.IsNullOrEmpty(cmd)) return;

        if (cmd[0] == '%')
        {
            ProcessExtendedCommand(cmd[1..]);
            return;
        }

        if (cmd.StartsWith("G04")) return;
        if (cmd is "M02" or "M00" or "M01") return;

        // Strip G54 prefix (PADS legacy)
        if (cmd.StartsWith("G54")) cmd = cmd[3..];

        if (cmd == "G36") { StartRegion(); return; }
        if (cmd == "G37") { EndRegion(); return; }
        if (cmd == "G74") { _multiQuadrant = false; return; }
        if (cmd == "G75") { _multiQuadrant = true; return; }
        if (cmd == "G70") { _isMetric = false; return; }
        if (cmd == "G71") { _isMetric = true; return; }

        ParseCompoundCommand(cmd);
    }

    private void ProcessExtendedCommand(string cmd)
    {
        if (cmd.StartsWith("FS")) { ParseFormatSpec(cmd); return; }
        if (cmd.StartsWith("MO")) { _isMetric = cmd.Contains("MM"); return; }
        if (cmd.StartsWith("AM")) { ParseApertureMacro(cmd); return; }
        if (cmd.StartsWith("AD")) { ParseApertureDefinition(cmd); return; }
        if (cmd.StartsWith("LP")) { _clearPolarity = cmd.StartsWith("LPC"); return; }
        // SR, IN, IP, TF/TA/TO/TD and other extended commands are not used.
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

        // D-code on its own: aperture selection (D10 and up) or operation code.
        var dOnlyMatch = Regex.Match(cmd, @"^D(\d+)$");
        if (dOnlyMatch.Success)
        {
            var dCode = int.Parse(dOnlyMatch.Groups[1].Value);
            if (dCode >= 10) { SelectAperture(dCode); return; }

            // D01/D02 alone only set the operation for the coordinates that
            // follow; D03 alone flashes at the current point.
            if (dCode != 3) { _lastOperation = dCode; return; }
        }

        // Coordinate data with optional D-code
        if (cmd[0] is 'X' or 'Y' or 'I' or 'J' or 'D')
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
                var isArc = _interpolation != InterpolationMode.Linear;
                var arc = isArc ? ResolveArc(_currentPos, newPos, i ?? 0, j ?? 0) : default;

                if (_regionMode && _regionPath != null)
                {
                    if (_regionPath.PointCount == 0)
                        _regionPath.MoveTo(_currentPos);

                    if (isArc)
                        AddArcToPath(_regionPath, _currentPos, newPos, arc);
                    else
                        _regionPath.LineTo(newPos);
                }
                else
                {
                    var width = _currentAperture?.Parameters.Length > 0
                        ? _currentAperture.Parameters[0] : 0.254f;

                    if (isArc)
                    {
                        AddPrimitive(new ArcPrimitive
                        {
                            Start = _currentPos, End = newPos, Center = arc.Center,
                            Width = width,
                            IsClockwise = _interpolation == InterpolationMode.ClockwiseArc,
                            IsFullCircle = arc.IsFullCircle,
                        });
                    }
                    else
                    {
                        // A rectangular aperture keeps its orientation along the stroke.
                        var rectHeight = 0f;
                        if (_currentAperture is { Shape: ApertureShape.Rectangle, ShapePath: null } rect)
                            rectHeight = rect.Parameters.Length > 1 ? rect.Parameters[1] : width;

                        AddPrimitive(new LinePrimitive
                        {
                            Start = _currentPos, End = newPos, Width = width,
                            RectHeight = rectHeight,
                        });
                    }
                }
                break;

            case 2: // D02 - Move
                if (_regionMode && _regionPath != null)
                    _regionPath.MoveTo(newPos);
                break;

            case 3: // D03 - Flash
                if (_currentAperture != null)
                {
                    AddPrimitive(new FlashPrimitive
                    {
                        Center = newPos, Aperture = _currentAperture,
                    });
                }
                break;
        }

        _currentPos = newPos;
    }

    private void AddPrimitive(GerberPrimitive primitive)
    {
        primitive.IsClear = _clearPolarity;
        _primitives.Add(primitive);
    }

    private readonly record struct ArcGeometry(SKPoint Center, float SweepDegrees, bool IsFullCircle);

    /// <summary>
    /// Find the center and sweep of an arc from its I/J offsets.
    /// G75 (multi-quadrant): I/J are signed, and an arc that ends where it
    /// starts is a full circle. G74 (single-quadrant): I/J are unsigned, so
    /// the center is the one of four candidates that gives an arc of at most
    /// 90 degrees in the commanded direction.
    /// </summary>
    private ArcGeometry ResolveArc(SKPoint start, SKPoint end, float i, float j)
    {
        var clockwise = _interpolation == InterpolationMode.ClockwiseArc;

        if (_multiQuadrant)
        {
            var center = new SKPoint(start.X + i, start.Y + j);
            if ((i != 0 || j != 0) && SKPoint.Distance(start, end) < 1e-6f)
                return new ArcGeometry(center, clockwise ? -360f : 360f, true);
            return new ArcGeometry(center, SweepDegrees(center, start, end, clockwise), false);
        }

        ArcGeometry? best = null;
        var bestError = float.MaxValue;
        foreach (var sx in new[] { 1f, -1f })
        {
            foreach (var sy in new[] { 1f, -1f })
            {
                var center = new SKPoint(start.X + sx * Math.Abs(i), start.Y + sy * Math.Abs(j));
                var sweep = SweepDegrees(center, start, end, clockwise);
                if (Math.Abs(sweep) > 90.5f) continue;

                var error = Math.Abs(SKPoint.Distance(center, start) - SKPoint.Distance(center, end));
                if (error < bestError)
                {
                    bestError = error;
                    best = new ArcGeometry(center, sweep, false);
                }
            }
        }

        if (best.HasValue) return best.Value;

        var fallback = new SKPoint(start.X + i, start.Y + j);
        return new ArcGeometry(fallback, SweepDegrees(fallback, start, end, clockwise), false);
    }

    private static float SweepDegrees(SKPoint center, SKPoint start, SKPoint end, bool clockwise)
    {
        var startAngle = Math.Atan2(start.Y - center.Y, start.X - center.X) * 180 / Math.PI;
        var endAngle = Math.Atan2(end.Y - center.Y, end.X - center.X) * 180 / Math.PI;
        var sweep = endAngle - startAngle;
        if (clockwise && sweep > 0) sweep -= 360;
        if (!clockwise && sweep < 0) sweep += 360;
        return (float)sweep;
    }

    private static void AddArcToPath(SKPath path, SKPoint start, SKPoint end, ArcGeometry arc)
    {
        var radius = SKPoint.Distance(arc.Center, start);
        if (radius < 1e-6f || arc.SweepDegrees == 0)
        {
            path.LineTo(end);
            return;
        }

        var oval = new SKRect(arc.Center.X - radius, arc.Center.Y - radius,
                              arc.Center.X + radius, arc.Center.Y + radius);
        var startAngle = (float)(Math.Atan2(start.Y - arc.Center.Y, start.X - arc.Center.X) * 180 / Math.PI);

        // Keep each piece at 180 degrees or less so a full circle is not
        // collapsed into nothing.
        var pieces = (int)Math.Ceiling(Math.Abs(arc.SweepDegrees) / 180f);
        var step = arc.SweepDegrees / pieces;
        for (int k = 0; k < pieces; k++)
            path.ArcTo(oval, startAngle + step * k, step, false);

        path.LineTo(end); // land exactly on the commanded end point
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

    private void ParseApertureMacro(string cmd)
    {
        // "AMNAME*statement*statement*"
        var parts = cmd.Split('*');
        var name = parts[0][2..].Trim();
        if (name.Length == 0) return;
        _macros[name] = new ApertureMacro(parts.Skip(1));
    }

    private void ParseApertureDefinition(string cmd)
    {
        var match = Regex.Match(cmd, @"^ADD(\d+)([A-Za-z_.$][A-Za-z0-9_.$]*)(?:,(.*))?$");
        if (!match.Success) return;

        var code = int.Parse(match.Groups[1].Value);
        var name = match.Groups[2].Value;
        var paramStr = match.Groups[3].Success ? match.Groups[3].Value : "";

        var parameters = paramStr.Length > 0
            ? paramStr.Split('X').Select(s => ParseFloat(s)).ToArray()
            : Array.Empty<float>();

        var unitScale = _isMetric ? 1f : 25.4f;

        ApertureShape? standard = name switch
        {
            "C" => ApertureShape.Circle,
            "R" => ApertureShape.Rectangle,
            "O" => ApertureShape.Obround,
            "P" => ApertureShape.Polygon,
            _ => null,
        };

        if (standard == null)
        {
            if (!_macros.TryGetValue(name, out var macro)) return;

            var outline = macro.Build(parameters, unitScale);
            var b = outline.Bounds;
            _apertures[code] = new ApertureDefinition
            {
                Code = code, Shape = ApertureShape.Macro,
                Parameters = new[] { Math.Max(b.Width, b.Height) },
                ShapePath = outline,
            };
            return;
        }

        // Scale lengths to mm. Polygon vertex count and rotation are not lengths.
        var shape = standard.Value;
        var holeIndex = shape switch
        {
            ApertureShape.Circle => 1,
            ApertureShape.Polygon => 3,
            _ => 2,
        };
        for (int i = 0; i < parameters.Length; i++)
        {
            var isLength = shape == ApertureShape.Polygon ? i is 0 or 3 : true;
            if (isLength) parameters[i] *= unitScale;
        }

        SKPath? withHole = null;
        if (parameters.Length > holeIndex && parameters[holeIndex] > 0)
        {
            using var body = ApertureDefinition.BuildStandardPath(shape, parameters);
            using var hole = new SKPath();
            hole.AddCircle(0, 0, parameters[holeIndex] / 2);
            withHole = body.Op(hole, SKPathOp.Difference);
        }

        _apertures[code] = new ApertureDefinition
        {
            Code = code, Shape = shape, Parameters = parameters, ShapePath = withHole,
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
            AddPrimitive(new RegionPrimitive { Path = _regionPath });
        }
        _regionMode = false;
        _regionPath = null;
    }

    private float ParseCoordinate(string numStr)
    {
        var totalDigits = _intDigits + _decDigits;
        var negative = numStr.StartsWith('-');
        var digits = numStr.TrimStart('-', '+');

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
