// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;

namespace Starling.Common.Canvas;

/// <summary>An sRGB color with straight (not premultiplied) alpha from 0 to 1.</summary>
public readonly record struct CanvasColor(byte R, byte G, byte B, double Alpha)
{
    public static CanvasColor Black { get; } = new(0, 0, 0, 1);

    public static CanvasColor TransparentBlack { get; } = new(0, 0, 0, 0);
}

/// <summary>A gradient color stop. <see cref="Offset"/> is in 0..1.</summary>
public readonly record struct CanvasColorStop(double Offset, CanvasColor Color);

/// <summary>What a fill, stroke or text operation paints with. The coordinates
/// of gradients and the pattern matrix are in the user space of the
/// operation's transform.</summary>
public abstract record CanvasPaint;

public sealed record CanvasSolidPaint(CanvasColor Color) : CanvasPaint;

/// <summary>Stops are sorted by offset, in the order they were added for equal offsets.</summary>
public sealed record CanvasLinearGradientPaint(double X0, double Y0, double X1, double Y1, IReadOnlyList<CanvasColorStop> Stops) : CanvasPaint;

public sealed record CanvasRadialGradientPaint(double X0, double Y0, double R0, double X1, double Y1, double R1, IReadOnlyList<CanvasColorStop> Stops) : CanvasPaint;

/// <summary><see cref="StartAngle"/> is in radians, clockwise from the positive x axis.</summary>
public sealed record CanvasConicGradientPaint(double StartAngle, double X, double Y, IReadOnlyList<CanvasColorStop> Stops) : CanvasPaint;

/// <summary>A pattern tile. <see cref="Transform"/> maps tile space into user space.</summary>
public sealed record CanvasPatternPaint(DecodedImage Image, bool RepeatX, bool RepeatY, CanvasMatrix Transform) : CanvasPaint;
