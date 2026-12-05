// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Canvas;
using Starling.Dom;

namespace Starling.Html.Canvas;

/// <summary>One corner radius of <c>roundRect</c>: a circle when both
/// radii match, otherwise an ellipse.</summary>
public readonly record struct CanvasCornerRadius(double X, double Y);

/// <summary>
/// The <c>CanvasPath</c> mixin (HTML §4.12.5.1.6) over a <see cref="CanvasPath"/>.
/// Each command maps its points through a transform before it stores them:
/// the context passes its current transform and <see cref="Path2D"/> passes
/// the identity.
/// </summary>
public sealed class CanvasPathBuilder
{
    /// <summary>The most points one path holds. A command that would pass it
    /// adds nothing, so repeated <c>addPath</c> cannot double a path without
    /// bound, and one fill or hit test walks a bounded number of segments.</summary>
    public const int MaxPoints = 1 << 18;

    private const double Tau = Math.PI * 2;

    private double _lastX;
    private double _lastY;
    private double _startX;
    private double _startY;
    private bool _hasSubpath;

    public CanvasPath Path { get; } = new();

    public void Clear()
    {
        Path.Clear();
        _hasSubpath = false;
    }

    public void MoveTo(double x, double y, CanvasMatrix transform)
    {
        if (!Finite(x, y) || !HasRoom(1))
        {
            return;
        }

        var (dx, dy) = transform.Apply(x, y);
        MoveToDevice(dx, dy);
    }

    public void LineTo(double x, double y, CanvasMatrix transform)
    {
        if (!Finite(x, y) || !HasRoom(1))
        {
            return;
        }

        var (dx, dy) = transform.Apply(x, y);
        if (!_hasSubpath)
        {
            MoveToDevice(dx, dy);
            return;
        }

        LineToDevice(dx, dy);
    }

    public void QuadraticCurveTo(double cpx, double cpy, double x, double y, CanvasMatrix transform)
    {
        if (!Finite(cpx, cpy, x, y) || !HasRoom(3))
        {
            return;
        }

        EnsureSubpath(cpx, cpy, transform);
        var (qx, qy) = transform.Apply(cpx, cpy);
        var (ex, ey) = transform.Apply(x, y);

        // A quadratic curve is the cubic whose controls lie two thirds of the
        // way from each end point to the quadratic control point.
        Path.CubicTo(
            _lastX + (qx - _lastX) * 2 / 3, _lastY + (qy - _lastY) * 2 / 3,
            ex + (qx - ex) * 2 / 3, ey + (qy - ey) * 2 / 3,
            ex, ey);
        SetLast(ex, ey);
    }

    public void BezierCurveTo(double cp1x, double cp1y, double cp2x, double cp2y, double x, double y, CanvasMatrix transform)
    {
        if (!Finite(cp1x, cp1y, cp2x, cp2y) || !Finite(x, y) || !HasRoom(3))
        {
            return;
        }

        EnsureSubpath(cp1x, cp1y, transform);
        var (ax, ay) = transform.Apply(cp1x, cp1y);
        var (bx, by) = transform.Apply(cp2x, cp2y);
        var (ex, ey) = transform.Apply(x, y);
        Path.CubicTo(ax, ay, bx, by, ex, ey);
        SetLast(ex, ey);
    }

    public void ClosePath()
    {
        if (!_hasSubpath)
        {
            return;
        }

        Path.Close();

        // The next subpath starts at the first point of the closed one.
        Path.MoveTo(_startX, _startY);
        SetLast(_startX, _startY);
    }

    public void Rect(double x, double y, double w, double h, CanvasMatrix transform)
    {
        if (!Finite(x, y, w, h) || !HasRoom(6))
        {
            return;
        }

        MoveTo(x, y, transform);
        LineTo(x + w, y, transform);
        LineTo(x + w, y + h, transform);
        LineTo(x, y + h, transform);
        ClosePath();
    }

    /// <summary>HTML §4.12.5.1.6 <c>arcTo</c>. Throws <c>IndexSizeError</c> for a negative radius.</summary>
    public void ArcTo(double x1, double y1, double x2, double y2, double radius, CanvasMatrix transform)
    {
        if (!Finite(x1, y1, x2, y2) || !double.IsFinite(radius))
        {
            return;
        }

        EnsureSubpath(x1, y1, transform);
        if (radius < 0)
        {
            throw DomException.Create("IndexSizeError", "The radius is negative.");
        }

        if (transform.Invert() is not { } inverse || !HasRoom(8))
        {
            return;
        }

        var (x0, y0) = inverse.Apply(_lastX, _lastY);
        if ((x0 == x1 && y0 == y1) || (x1 == x2 && y1 == y2) || radius == 0)
        {
            LineTo(x1, y1, transform);
            return;
        }

        // The tangent points lie where a circle of the radius touches both
        // lines through (x1, y1).
        double ux = x0 - x1, uy = y0 - y1, vx = x2 - x1, vy = y2 - y1;
        var lu = Math.Sqrt(ux * ux + uy * uy);
        var lv = Math.Sqrt(vx * vx + vy * vy);
        var cross = ux * vy - uy * vx;
        if (Math.Abs(cross) <= 1e-12 * lu * lv)
        {
            LineTo(x1, y1, transform);
            return;
        }

        ux /= lu;
        uy /= lu;
        vx /= lv;
        vy /= lv;
        var cos = Math.Clamp(ux * vx + uy * vy, -1, 1);
        var half = Math.Acos(cos) / 2;
        var distance = radius / Math.Tan(half);
        double t0x = x1 + ux * distance, t0y = y1 + uy * distance;
        double t1x = x1 + vx * distance, t1y = y1 + vy * distance;
        var toCenter = radius / Math.Sin(half);
        double bx = ux + vx, by = uy + vy;
        var lb = Math.Sqrt(bx * bx + by * by);
        double cx = x1 + bx / lb * toCenter, cy = y1 + by / lb * toCenter;
        var start = Math.Atan2(t0y - cy, t0x - cx);
        var end = Math.Atan2(t1y - cy, t1x - cx);
        var counterclockwise = cross > 0;
        LineTo(t0x, t0y, transform);
        AppendArc(cx, cy, radius, radius, 0, start, Sweep(start, end, counterclockwise), transform);
    }

    /// <summary>HTML §4.12.5.1.6 <c>arc</c>. Throws <c>IndexSizeError</c> for a negative radius.</summary>
    public void Arc(double x, double y, double radius, double startAngle, double endAngle, bool counterclockwise, CanvasMatrix transform) =>
        Ellipse(x, y, radius, radius, 0, startAngle, endAngle, counterclockwise, transform);

    /// <summary>HTML §4.12.5.1.6 <c>ellipse</c>. Throws <c>IndexSizeError</c> for a negative radius.</summary>
    public void Ellipse(double x, double y, double radiusX, double radiusY, double rotation, double startAngle, double endAngle,
        bool counterclockwise, CanvasMatrix transform)
    {
        if (!Finite(x, y, radiusX, radiusY) || !Finite(rotation, startAngle, endAngle))
        {
            return;
        }

        if (radiusX < 0 || radiusY < 0)
        {
            throw DomException.Create("IndexSizeError", "The radius is negative.");
        }

        if (!HasRoom(16))
        {
            return;
        }

        double sweep;
        if (!counterclockwise && endAngle - startAngle >= Tau)
        {
            sweep = Tau;
        }
        else if (counterclockwise && startAngle - endAngle >= Tau)
        {
            sweep = -Tau;
        }
        else
        {
            sweep = Sweep(startAngle, endAngle, counterclockwise);
        }

        var (sx, sy) = EllipsePoint(x, y, radiusX, radiusY, rotation, startAngle);
        LineTo(sx, sy, transform);
        AppendArc(x, y, radiusX, radiusY, rotation, startAngle, sweep, transform);
    }

    /// <summary>
    /// HTML §4.12.5.1.6 <c>roundRect</c> with radii already converted from
    /// script. Throws <see cref="ArgumentOutOfRangeException"/>, which script
    /// sees as a <c>RangeError</c>, for a wrong radius count or a negative radius.
    /// </summary>
    public void RoundRect(double x, double y, double w, double h, IReadOnlyList<CanvasCornerRadius> radii, CanvasMatrix transform)
    {
        ArgumentNullException.ThrowIfNull(radii);
        if (!Finite(x, y, w, h))
        {
            return;
        }

        if (radii.Count is < 1 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(radii), "roundRect takes one to four radii.");
        }

        foreach (var radius in radii)
        {
            if (!double.IsFinite(radius.X) || !double.IsFinite(radius.Y))
            {
                return;
            }

            if (radius.X < 0 || radius.Y < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(radii), "A corner radius is negative.");
            }
        }

        if (!HasRoom(20))
        {
            return;
        }

        var (upperLeft, upperRight, lowerRight, lowerLeft) = radii.Count switch
        {
            1 => (radii[0], radii[0], radii[0], radii[0]),
            2 => (radii[0], radii[1], radii[0], radii[1]),
            3 => (radii[0], radii[1], radii[2], radii[1]),
            _ => (radii[0], radii[1], radii[2], radii[3]),
        };

        if (w < 0)
        {
            (upperLeft, upperRight) = (upperRight, upperLeft);
            (lowerLeft, lowerRight) = (lowerRight, lowerLeft);
        }

        if (h < 0)
        {
            (upperLeft, lowerLeft) = (lowerLeft, upperLeft);
            (upperRight, lowerRight) = (lowerRight, upperRight);
        }

        var top = upperLeft.X + upperRight.X;
        var right = upperRight.Y + lowerRight.Y;
        var bottom = lowerRight.X + lowerLeft.X;
        var left = upperLeft.Y + lowerLeft.Y;
        var scale = Math.Min(Math.Min(Ratio(Math.Abs(w), top), Ratio(Math.Abs(h), right)), Math.Min(Ratio(Math.Abs(w), bottom), Ratio(Math.Abs(h), left)));
        if (scale < 1)
        {
            upperLeft = Scaled(upperLeft, scale);
            upperRight = Scaled(upperRight, scale);
            lowerRight = Scaled(lowerRight, scale);
            lowerLeft = Scaled(lowerLeft, scale);
        }

        // The signs keep each corner inside the rectangle when w or h is negative.
        double sx = w < 0 ? -1 : 1, sy = h < 0 ? -1 : 1;
        MoveTo(x + sx * upperLeft.X, y, transform);
        LineTo(x + w - sx * upperRight.X, y, transform);
        Corner(x + w - sx * upperRight.X, y + sy * upperRight.Y, sx * upperRight.X, sy * upperRight.Y, 0, transform);
        LineTo(x + w, y + h - sy * lowerRight.Y, transform);
        Corner(x + w - sx * lowerRight.X, y + h - sy * lowerRight.Y, sx * lowerRight.X, sy * lowerRight.Y, 1, transform);
        LineTo(x + sx * lowerLeft.X, y + h, transform);
        Corner(x + sx * lowerLeft.X, y + h - sy * lowerLeft.Y, sx * lowerLeft.X, sy * lowerLeft.Y, 2, transform);
        LineTo(x, y + sy * upperLeft.Y, transform);
        Corner(x + sx * upperLeft.X, y + sy * upperLeft.Y, sx * upperLeft.X, sy * upperLeft.Y, 3, transform);
        ClosePath();
        MoveTo(x, y, transform);
    }

    /// <summary>Appends <paramref name="other"/> mapped through <paramref name="transform"/>.</summary>
    public void Append(CanvasPathBuilder other, CanvasMatrix transform)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.Path.IsEmpty || !HasRoom(other.Path.PointCount))
        {
            return;
        }

        var (lastX, lastY) = transform.Apply(other._lastX, other._lastY);
        var (startX, startY) = transform.Apply(other._startX, other._startY);
        Path.Append(other.Path, transform);
        _hasSubpath = true;
        _lastX = lastX;
        _lastY = lastY;
        _startX = startX;
        _startY = startY;
    }

    private static double Ratio(double length, double sum) => sum > 0 ? length / sum : double.PositiveInfinity;

    private static CanvasCornerRadius Scaled(CanvasCornerRadius radius, double scale) => new(radius.X * scale, radius.Y * scale);

    // A quarter ellipse around (cx, cy) from the corner's start side, turning
    // clockwise for positive radii. quadrant 0 starts at the top.
    private void Corner(double cx, double cy, double rx, double ry, int quadrant, CanvasMatrix transform)
    {
        if (rx == 0 || ry == 0)
        {
            return;
        }

        var start = (quadrant - 1) * Math.PI / 2;
        AppendArcPoints(cx, cy, rx, ry, start, Math.PI / 2, transform);
    }

    private static double Sweep(double start, double end, bool counterclockwise)
    {
        if (counterclockwise)
        {
            var back = (start - end) % Tau;
            return back < 0 ? -(back + Tau) : -back;
        }

        var forward = (end - start) % Tau;
        return forward < 0 ? forward + Tau : forward;
    }

    private static (double X, double Y) EllipsePoint(double cx, double cy, double rx, double ry, double rotation, double angle)
    {
        double px = rx * Math.Cos(angle), py = ry * Math.Sin(angle);
        double cos = Math.Cos(rotation), sin = Math.Sin(rotation);
        return (cx + px * cos - py * sin, cy + px * sin + py * cos);
    }

    private void AppendArc(double cx, double cy, double rx, double ry, double rotation, double start, double sweep, CanvasMatrix transform)
    {
        var rotate = new CanvasMatrix(Math.Cos(rotation), Math.Sin(rotation), -Math.Sin(rotation), Math.Cos(rotation), cx, cy);
        AppendArcPoints(0, 0, rx, ry, start, sweep, transform.Multiply(rotate));
    }

    // Cubic segments of at most a quarter turn each; the points are on the
    // ellipse (cx + rx cos t, cy + ry sin t) mapped through the transform.
    private void AppendArcPoints(double cx, double cy, double rx, double ry, double start, double sweep, CanvasMatrix transform)
    {
        if (sweep == 0)
        {
            return;
        }

        var segments = (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2) - 1e-9);
        segments = Math.Clamp(segments, 1, 4);
        var step = sweep / segments;
        var k = 4.0 / 3 * Math.Tan(step / 4);
        var angle = start;
        for (var i = 0; i < segments; i++)
        {
            var next = angle + step;
            double cos0 = Math.Cos(angle), sin0 = Math.Sin(angle), cos1 = Math.Cos(next), sin1 = Math.Sin(next);
            var (ax, ay) = transform.Apply(cx + rx * (cos0 - k * sin0), cy + ry * (sin0 + k * cos0));
            var (bx, by) = transform.Apply(cx + rx * (cos1 + k * sin1), cy + ry * (sin1 - k * cos1));
            var (ex, ey) = transform.Apply(cx + rx * cos1, cy + ry * sin1);
            Path.CubicTo(ax, ay, bx, by, ex, ey);
            SetLast(ex, ey);
            angle = next;
        }
    }

    private void EnsureSubpath(double x, double y, CanvasMatrix transform)
    {
        if (!_hasSubpath)
        {
            var (dx, dy) = transform.Apply(x, y);
            MoveToDevice(dx, dy);
        }
    }

    private void MoveToDevice(double x, double y)
    {
        Path.MoveTo(x, y);
        _hasSubpath = true;
        _startX = x;
        _startY = y;
        SetLast(x, y);
    }

    private void LineToDevice(double x, double y)
    {
        Path.LineTo(x, y);
        SetLast(x, y);
    }

    private void SetLast(double x, double y)
    {
        _lastX = x;
        _lastY = y;
    }

    private bool HasRoom(int points) => Path.PointCount <= MaxPoints - points;

    private static bool Finite(double a, double b) => double.IsFinite(a) && double.IsFinite(b);

    private static bool Finite(double a, double b, double c) => double.IsFinite(a) && double.IsFinite(b) && double.IsFinite(c);

    private static bool Finite(double a, double b, double c, double d) => Finite(a, b) && Finite(c, d);
}
