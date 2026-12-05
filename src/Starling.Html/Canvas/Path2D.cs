// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Common.Canvas;

namespace Starling.Html.Canvas;

/// <summary>HTML §4.12.5.1.7: a path object that a context can fill, stroke
/// or clip with, in the coordinate space current at that call.</summary>
public sealed class Path2D
{
    private static readonly CanvasMatrix Identity = CanvasMatrix.Identity;

    public Path2D()
    {
    }

    /// <summary>A copy of <paramref name="other"/>.</summary>
    public Path2D(Path2D other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Builder.Append(other.Builder, Identity);
    }

    /// <summary>The path that SVG path data describes, up to its first error,
    /// as SVG 2 §9.5.4 requires.</summary>
    public Path2D(string pathData)
    {
        ArgumentNullException.ThrowIfNull(pathData);
        new SvgPathDataParser(pathData, Builder).Parse();
    }

    public CanvasPathBuilder Builder { get; } = new();

    public void ClosePath() => Builder.ClosePath();

    public void MoveTo(double x, double y) => Builder.MoveTo(x, y, Identity);

    public void LineTo(double x, double y) => Builder.LineTo(x, y, Identity);

    public void QuadraticCurveTo(double cpx, double cpy, double x, double y) => Builder.QuadraticCurveTo(cpx, cpy, x, y, Identity);

    public void BezierCurveTo(double cp1x, double cp1y, double cp2x, double cp2y, double x, double y) =>
        Builder.BezierCurveTo(cp1x, cp1y, cp2x, cp2y, x, y, Identity);

    public void ArcTo(double x1, double y1, double x2, double y2, double radius) => Builder.ArcTo(x1, y1, x2, y2, radius, Identity);

    public void Rect(double x, double y, double w, double h) => Builder.Rect(x, y, w, h, Identity);

    public void RoundRect(double x, double y, double w, double h, IReadOnlyList<CanvasCornerRadius> radii) =>
        Builder.RoundRect(x, y, w, h, radii, Identity);

    public void Arc(double x, double y, double radius, double startAngle, double endAngle, bool counterclockwise) =>
        Builder.Arc(x, y, radius, startAngle, endAngle, counterclockwise, Identity);

    public void Ellipse(double x, double y, double radiusX, double radiusY, double rotation, double startAngle, double endAngle, bool counterclockwise) =>
        Builder.Ellipse(x, y, radiusX, radiusY, rotation, startAngle, endAngle, counterclockwise, Identity);

    /// <summary>HTML §4.12.5.1.7 <c>addPath</c>. A transform with a
    /// non-finite element adds nothing.</summary>
    public void AddPath(Path2D path, CanvasMatrix transform)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!transform.IsFinite)
        {
            return;
        }

        Builder.Append(path.Builder, transform);
    }

    /// <summary>The SVG 2 path data grammar, read in one pass over the text.</summary>
    private ref struct SvgPathDataParser(string text, CanvasPathBuilder builder)
    {
        private int _position;
        private double _x;
        private double _y;
        private double _startX;
        private double _startY;
        private double _controlX;
        private double _controlY;
        private char _previous;

        public void Parse()
        {
            SkipSpace();
            if (_position < text.Length && text[_position] is not ('M' or 'm'))
            {
                return;
            }

            var command = '\0';
            while (true)
            {
                SkipSpace();
                if (_position >= text.Length)
                {
                    return;
                }

                var c = text[_position];
                if (char.IsAsciiLetter(c))
                {
                    command = c;
                    _position++;
                }
                else if (command is '\0' or 'Z' or 'z')
                {
                    return;
                }
                else if (command == 'M')
                {
                    // Extra coordinate pairs after a move are implicit lines.
                    command = 'L';
                }
                else if (command == 'm')
                {
                    command = 'l';
                }

                if (!Command(command))
                {
                    return;
                }

                Comma();
            }
        }

        private bool Command(char command)
        {
            var relative = char.IsAsciiLetterLower(command);
            double ox = relative ? _x : 0, oy = relative ? _y : 0;
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    {
                        if (!Pair(out var x, out var y))
                        {
                            return false;
                        }

                        builder.MoveTo(ox + x, oy + y, Identity);
                        _startX = _x = ox + x;
                        _startY = _y = oy + y;
                        break;
                    }

                case 'L':
                    {
                        if (!Pair(out var x, out var y))
                        {
                            return false;
                        }

                        LineTo(ox + x, oy + y);
                        break;
                    }

                case 'H':
                    {
                        if (!Number(out var x))
                        {
                            return false;
                        }

                        LineTo(ox + x, _y);
                        break;
                    }

                case 'V':
                    {
                        if (!Number(out var y))
                        {
                            return false;
                        }

                        LineTo(_x, oy + y);
                        break;
                    }

                case 'C':
                    {
                        if (!Pair(out var x1, out var y1) || !Pair(out var x2, out var y2) || !Pair(out var x, out var y))
                        {
                            return false;
                        }

                        CubicTo(ox + x1, oy + y1, ox + x2, oy + y2, ox + x, oy + y);
                        break;
                    }

                case 'S':
                    {
                        if (!Pair(out var x2, out var y2) || !Pair(out var x, out var y))
                        {
                            return false;
                        }

                        var smooth = char.ToUpperInvariant(_previous) is 'C' or 'S';
                        CubicTo(smooth ? 2 * _x - _controlX : _x, smooth ? 2 * _y - _controlY : _y, ox + x2, oy + y2, ox + x, oy + y);
                        break;
                    }

                case 'Q':
                    {
                        if (!Pair(out var x1, out var y1) || !Pair(out var x, out var y))
                        {
                            return false;
                        }

                        QuadTo(ox + x1, oy + y1, ox + x, oy + y);
                        break;
                    }

                case 'T':
                    {
                        if (!Pair(out var x, out var y))
                        {
                            return false;
                        }

                        var smooth = char.ToUpperInvariant(_previous) is 'Q' or 'T';
                        QuadTo(smooth ? 2 * _x - _controlX : _x, smooth ? 2 * _y - _controlY : _y, ox + x, oy + y);
                        break;
                    }

                case 'A':
                    {
                        if (!Number(out var rx) || !Comma() || !Number(out var ry) || !Comma() || !Number(out var angle) || !Comma()
                            || !Flag(out var large) || !Comma() || !Flag(out var sweep) || !Comma() || !Pair(out var x, out var y))
                        {
                            return false;
                        }

                        ArcTo(rx, ry, angle, large, sweep, ox + x, oy + y);
                        break;
                    }

                case 'Z':
                    builder.ClosePath();
                    _x = _startX;
                    _y = _startY;
                    break;
                default:
                    return false;
            }

            _previous = command;
            return true;
        }

        private void LineTo(double x, double y)
        {
            builder.LineTo(x, y, Identity);
            _x = x;
            _y = y;
        }

        private void CubicTo(double x1, double y1, double x2, double y2, double x, double y)
        {
            builder.BezierCurveTo(x1, y1, x2, y2, x, y, Identity);
            _controlX = x2;
            _controlY = y2;
            _x = x;
            _y = y;
        }

        private void QuadTo(double x1, double y1, double x, double y)
        {
            builder.QuadraticCurveTo(x1, y1, x, y, Identity);
            _controlX = x1;
            _controlY = y1;
            _x = x;
            _y = y;
        }

        // SVG 2 §9.5.1 and appendix B.2.4: the endpoint arc as a center arc.
        private void ArcTo(double rx, double ry, double degrees, bool large, bool sweep, double x, double y)
        {
            if ((x == _x && y == _y) || !double.IsFinite(x) || !double.IsFinite(y))
            {
                _x = x;
                _y = y;
                return;
            }

            rx = Math.Abs(rx);
            ry = Math.Abs(ry);
            if (rx == 0 || ry == 0)
            {
                LineTo(x, y);
                return;
            }

            var phi = degrees % 360 * Math.PI / 180;
            double cos = Math.Cos(phi), sin = Math.Sin(phi);
            double dx = (_x - x) / 2, dy = (_y - y) / 2;
            var x1 = cos * dx + sin * dy;
            var y1 = -sin * dx + cos * dy;
            var lambda = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
            if (lambda > 1)
            {
                var root = Math.Sqrt(lambda);
                rx *= root;
                ry *= root;
            }

            var numerator = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1;
            var denominator = rx * rx * y1 * y1 + ry * ry * x1 * x1;
            var factor = Math.Sqrt(Math.Max(0, numerator / denominator)) * (large == sweep ? -1 : 1);
            var cx1 = factor * rx * y1 / ry;
            var cy1 = -factor * ry * x1 / rx;
            var cx = cos * cx1 - sin * cy1 + (_x + x) / 2;
            var cy = sin * cx1 + cos * cy1 + (_y + y) / 2;
            var start = Math.Atan2((y1 - cy1) / ry, (x1 - cx1) / rx);
            var end = Math.Atan2((-y1 - cy1) / ry, (-x1 - cx1) / rx);
            var delta = end - start;
            if (sweep && delta < 0)
            {
                delta += 2 * Math.PI;
            }
            else if (!sweep && delta > 0)
            {
                delta -= 2 * Math.PI;
            }

            builder.Ellipse(cx, cy, rx, ry, phi, start, start + delta, !sweep, Identity);
            _x = x;
            _y = y;
        }

        private void SkipSpace()
        {
            while (_position < text.Length && text[_position] is ' ' or '\t' or '\n' or '\f' or '\r')
            {
                _position++;
            }
        }

        // An optional comma with spaces on either side.
        private bool Comma()
        {
            SkipSpace();
            if (_position < text.Length && text[_position] == ',')
            {
                _position++;
                SkipSpace();
            }

            return true;
        }

        private bool Pair(out double x, out double y)
        {
            y = 0;
            return Number(out x) && Comma() && Number(out y);
        }

        private bool Flag(out bool value)
        {
            SkipSpace();
            value = false;
            if (_position >= text.Length || text[_position] is not ('0' or '1'))
            {
                return false;
            }

            value = text[_position] == '1';
            _position++;
            return true;
        }

        private bool Number(out double value)
        {
            SkipSpace();
            value = 0;
            var start = _position;
            if (_position < text.Length && text[_position] is '+' or '-')
            {
                _position++;
            }

            var digits = Digits();
            if (_position < text.Length && text[_position] == '.')
            {
                _position++;
                digits += Digits();
            }

            if (digits == 0)
            {
                _position = start;
                return false;
            }

            if (_position < text.Length && text[_position] is 'e' or 'E')
            {
                var mark = _position;
                _position++;
                if (_position < text.Length && text[_position] is '+' or '-')
                {
                    _position++;
                }

                if (Digits() == 0)
                {
                    _position = mark;
                }
            }

            value = double.Parse(text.AsSpan(start, _position - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            return double.IsFinite(value);
        }

        private int Digits()
        {
            var count = 0;
            while (_position < text.Length && char.IsAsciiDigit(text[_position]))
            {
                _position++;
                count++;
            }

            return count;
        }
    }
}
