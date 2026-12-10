using System.Globalization;
using SkiaSharp;

namespace GerberViewer.Parsing;

/// <summary>
/// An aperture macro (%AM). Holds the macro body and turns it into an
/// outline once the %AD command supplies the modifier values ($1, $2, ...).
/// Supports primitives 1 (circle), 2/20 (vector line), 21 (center line),
/// 22 (lower-left line), 4 (outline), 5 (polygon) and 7 (thermal),
/// with exposure on/off, variables and arithmetic expressions.
/// </summary>
public class ApertureMacro
{
    private readonly List<string> _statements;

    public ApertureMacro(IEnumerable<string> statements)
    {
        _statements = statements.Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
    }

    /// <summary>
    /// Build the outline centred on the origin. Macro dimensions are in file
    /// units; <paramref name="unitScale"/> converts the result to mm.
    /// </summary>
    public SKPath Build(float[] modifiers, float unitScale)
    {
        var vars = new Dictionary<int, double>();
        for (int i = 0; i < modifiers.Length; i++)
            vars[i + 1] = modifiers[i];

        var result = new SKPath();

        foreach (var statement in _statements)
        {
            // Comment primitive: "0 text"
            if (statement == "0" || statement.StartsWith("0 ")) continue;

            // Variable definition: $4=$1x0.75
            if (statement[0] == '$')
            {
                var eq = statement.IndexOf('=');
                if (eq > 1 && int.TryParse(statement.AsSpan(1, eq - 1), out var varNum))
                    vars[varNum] = new Expression(statement[(eq + 1)..], vars).Evaluate();
                continue;
            }

            var v = statement.Split(',')
                .Select(part => new Expression(part, vars).Evaluate())
                .ToArray();
            if (v.Length == 0) continue;

            using var shape = BuildPrimitive(v, out var exposureOn);
            if (shape == null) continue;

            var combined = result.Op(shape, exposureOn ? SKPathOp.Union : SKPathOp.Difference);
            if (combined != null)
            {
                result.Dispose();
                result = combined;
            }
        }

        if (unitScale != 1f)
            result.Transform(SKMatrix.CreateScale(unitScale, unitScale));
        return result;
    }

    private static SKPath? BuildPrimitive(double[] v, out bool exposureOn)
    {
        exposureOn = true;
        var code = (int)Math.Round(v[0]);
        float F(int index) => index < v.Length ? (float)v[index] : 0f;

        var path = new SKPath();
        float rotation;

        switch (code)
        {
            case 1: // Circle: exposure, diameter, cx, cy [, rotation]
                exposureOn = F(1) != 0;
                path.AddCircle(F(3), F(4), F(2) / 2);
                rotation = F(5);
                break;

            case 2:
            case 20: // Vector line: exposure, width, x1, y1, x2, y2, rotation
            {
                exposureOn = F(1) != 0;
                float w = F(2), x1 = F(3), y1 = F(4), x2 = F(5), y2 = F(6);
                float dx = x2 - x1, dy = y2 - y1;
                var len = MathF.Sqrt(dx * dx + dy * dy);
                if (len <= 0) { path.Dispose(); return null; }
                float nx = -dy / len * w / 2, ny = dx / len * w / 2;
                path.MoveTo(x1 + nx, y1 + ny);
                path.LineTo(x2 + nx, y2 + ny);
                path.LineTo(x2 - nx, y2 - ny);
                path.LineTo(x1 - nx, y1 - ny);
                path.Close();
                rotation = F(7);
                break;
            }

            case 21: // Center line: exposure, width, height, cx, cy, rotation
            {
                exposureOn = F(1) != 0;
                float w = F(2), h = F(3), cx = F(4), cy = F(5);
                path.AddRect(new SKRect(cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2));
                rotation = F(6);
                break;
            }

            case 22: // Lower-left line: exposure, width, height, x, y, rotation
            {
                exposureOn = F(1) != 0;
                float w = F(2), h = F(3), x = F(4), y = F(5);
                path.AddRect(new SKRect(x, y, x + w, y + h));
                rotation = F(6);
                break;
            }

            case 4: // Outline: exposure, n, x0, y0, ... xn, yn, rotation
            {
                exposureOn = F(1) != 0;
                var pointCount = (int)Math.Round(v.Length > 2 ? v[2] : 0) + 1;
                if (pointCount < 3 || v.Length < 3 + pointCount * 2) { path.Dispose(); return null; }
                for (int i = 0; i < pointCount; i++)
                {
                    float x = F(3 + i * 2), y = F(4 + i * 2);
                    if (i == 0) path.MoveTo(x, y);
                    else path.LineTo(x, y);
                }
                path.Close();
                rotation = F(3 + pointCount * 2);
                break;
            }

            case 5: // Polygon: exposure, vertices, cx, cy, diameter, rotation
            {
                exposureOn = F(1) != 0;
                var n = (int)Math.Round(F(2));
                if (n < 3) { path.Dispose(); return null; }
                float cx = F(3), cy = F(4), r = F(5) / 2;
                for (int i = 0; i < n; i++)
                {
                    var a = 2 * Math.PI * i / n;
                    var x = cx + r * (float)Math.Cos(a);
                    var y = cy + r * (float)Math.Sin(a);
                    if (i == 0) path.MoveTo(x, y);
                    else path.LineTo(x, y);
                }
                path.Close();
                rotation = F(6);
                break;
            }

            case 7: // Thermal: cx, cy, outer dia, inner dia, gap, rotation
            {
                float cx = F(1), cy = F(2), outer = F(3), inner = F(4), gap = F(5);
                path.AddCircle(cx, cy, outer / 2);
                using var cut = new SKPath();
                cut.AddCircle(cx, cy, inner / 2);
                cut.AddRect(new SKRect(cx - outer, cy - gap / 2, cx + outer, cy + gap / 2));
                cut.AddRect(new SKRect(cx - gap / 2, cy - outer, cx + gap / 2, cy + outer));
                using var cutUnion = cut.Simplify() ?? new SKPath(cut);
                var ring = path.Op(cutUnion, SKPathOp.Difference);
                if (ring != null) { path.Dispose(); path = ring; }
                rotation = F(6);
                break;
            }

            default: // 6 (moire) and unknown primitives are skipped
                path.Dispose();
                return null;
        }

        if (rotation != 0)
            path.Transform(SKMatrix.CreateRotationDegrees(rotation));
        return path;
    }

    /// <summary>
    /// Arithmetic expression of a macro: numbers, $n variables, + - x / and
    /// parentheses ("x" is multiplication in Gerber).
    /// </summary>
    private sealed class Expression
    {
        private readonly string _text;
        private readonly Dictionary<int, double> _vars;
        private int _pos;

        public Expression(string text, Dictionary<int, double> vars)
        {
            _text = text.Replace(" ", "");
            _vars = vars;
        }

        public double Evaluate()
        {
            _pos = 0;
            return _text.Length == 0 ? 0 : ParseSum();
        }

        private double ParseSum()
        {
            var value = ParseProduct();
            while (_pos < _text.Length)
            {
                var c = _text[_pos];
                if (c == '+') { _pos++; value += ParseProduct(); }
                else if (c == '-') { _pos++; value -= ParseProduct(); }
                else break;
            }
            return value;
        }

        private double ParseProduct()
        {
            var value = ParseUnary();
            while (_pos < _text.Length)
            {
                var c = _text[_pos];
                if (c is 'x' or 'X') { _pos++; value *= ParseUnary(); }
                else if (c == '/')
                {
                    _pos++;
                    var divisor = ParseUnary();
                    value = divisor != 0 ? value / divisor : 0;
                }
                else break;
            }
            return value;
        }

        private double ParseUnary()
        {
            if (_pos < _text.Length && _text[_pos] == '-') { _pos++; return -ParseUnary(); }
            if (_pos < _text.Length && _text[_pos] == '+') { _pos++; return ParseUnary(); }
            return ParseAtom();
        }

        private double ParseAtom()
        {
            if (_pos >= _text.Length) return 0;

            var c = _text[_pos];
            if (c == '(')
            {
                _pos++;
                var value = ParseSum();
                if (_pos < _text.Length && _text[_pos] == ')') _pos++;
                return value;
            }

            if (c == '$')
            {
                _pos++;
                var start = _pos;
                while (_pos < _text.Length && char.IsDigit(_text[_pos])) _pos++;
                return int.TryParse(_text.AsSpan(start, _pos - start), out var n) &&
                       _vars.TryGetValue(n, out var varValue) ? varValue : 0;
            }

            var numStart = _pos;
            while (_pos < _text.Length && (char.IsDigit(_text[_pos]) || _text[_pos] == '.')) _pos++;
            if (_pos == numStart) { _pos++; return 0; } // skip an unexpected character
            return double.TryParse(_text.AsSpan(numStart, _pos - numStart), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var number) ? number : 0;
        }
    }
}
