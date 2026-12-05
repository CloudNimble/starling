// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Canvas;
using Starling.Common.Image;
using Starling.Css.Geometry;
using Starling.Dom;

namespace Starling.Html.Canvas;

public enum ImageSmoothingQuality
{
    Low,
    Medium,
    High,
}

public enum CanvasTextAlign
{
    Start,
    End,
    Left,
    Right,
    Center,
}

public enum CanvasTextBaseline
{
    Top,
    Hanging,
    Middle,
    Alphabetic,
    Ideographic,
    Bottom,
}

public enum CanvasDirection
{
    Ltr,
    Rtl,
    Inherit,
}

public enum CanvasFontKerning
{
    Auto,
    Normal,
    None,
}

public enum CanvasTextRendering
{
    Auto,
    OptimizeSpeed,
    OptimizeLegibility,
    GeometricPrecision,
}

/// <summary>HTML §4.12.5.1.1 <c>CanvasRenderingContext2DSettings</c>.</summary>
public sealed record CanvasContextSettings(bool Alpha, bool Desynchronized, bool WillReadFrequently)
{
    public static CanvasContextSettings Default { get; } = new(Alpha: true, Desynchronized: false, WillReadFrequently: false);
}

/// <summary>
/// HTML §4.12.5.1: the 2D context of a <c>&lt;canvas&gt;</c> element. It
/// keeps the drawing state, the current default path and the output bitmap,
/// and draws through the page's <see cref="ICanvasRasterizer"/>.
/// </summary>
public sealed class CanvasRenderingContext2D : ICanvasElementContext
{
    private const int MaxSide = 32767;

    private static readonly Dictionary<string, CanvasCompositeOperation> CompositeOperations = new(StringComparer.Ordinal)
    {
        ["source-over"] = CanvasCompositeOperation.SourceOver,
        ["source-in"] = CanvasCompositeOperation.SourceIn,
        ["source-out"] = CanvasCompositeOperation.SourceOut,
        ["source-atop"] = CanvasCompositeOperation.SourceAtop,
        ["destination-over"] = CanvasCompositeOperation.DestinationOver,
        ["destination-in"] = CanvasCompositeOperation.DestinationIn,
        ["destination-out"] = CanvasCompositeOperation.DestinationOut,
        ["destination-atop"] = CanvasCompositeOperation.DestinationAtop,
        ["lighter"] = CanvasCompositeOperation.Lighter,
        ["copy"] = CanvasCompositeOperation.Copy,
        ["xor"] = CanvasCompositeOperation.Xor,
        ["multiply"] = CanvasCompositeOperation.Multiply,
        ["screen"] = CanvasCompositeOperation.Screen,
        ["overlay"] = CanvasCompositeOperation.Overlay,
        ["darken"] = CanvasCompositeOperation.Darken,
        ["lighten"] = CanvasCompositeOperation.Lighten,
        ["color-dodge"] = CanvasCompositeOperation.ColorDodge,
        ["color-burn"] = CanvasCompositeOperation.ColorBurn,
        ["hard-light"] = CanvasCompositeOperation.HardLight,
        ["soft-light"] = CanvasCompositeOperation.SoftLight,
        ["difference"] = CanvasCompositeOperation.Difference,
        ["exclusion"] = CanvasCompositeOperation.Exclusion,
        ["hue"] = CanvasCompositeOperation.Hue,
        ["saturation"] = CanvasCompositeOperation.Saturation,
        ["color"] = CanvasCompositeOperation.Color,
        ["luminosity"] = CanvasCompositeOperation.Luminosity,
    };

    private readonly CanvasHost _host;
    private readonly Stack<DrawingState> _stack = new();
    private readonly CanvasPathBuilder _path = new();
    private DrawingState _state = new();
    private ICanvasSurface? _surface;

    private CanvasRenderingContext2D(Element canvas, CanvasHost host, CanvasContextSettings settings)
    {
        Canvas = canvas;
        _host = host;
        Settings = settings;
        (BitmapWidth, BitmapHeight) = SizeOf(canvas);
    }

    /// <summary>The canvas element this context draws on.</summary>
    public Element Canvas { get; }

    public CanvasContextSettings Settings { get; }

    /// <summary>HTML §4.12.5.1: false once content from another origin was
    /// drawn, after which script cannot read the pixels back.</summary>
    public bool OriginClean { get; private set; } = true;

    /// <summary>The bitmap width in pixels, from the <c>width</c> attribute.</summary>
    public int BitmapWidth { get; private set; }

    /// <summary>The bitmap height in pixels, from the <c>height</c> attribute.</summary>
    public int BitmapHeight { get; private set; }

    /// <summary>
    /// HTML §4.12.5 <c>getContext("2d")</c>: the element's 2D context,
    /// created with <paramref name="settings"/> on the first call. Returns
    /// null when the element already has a context of another kind.
    /// </summary>
    public static CanvasRenderingContext2D? GetOrCreate(Element canvas, CanvasHost host, CanvasContextSettings settings)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(settings);
        return CanvasElements.Bind(canvas, new CanvasRenderingContext2D(canvas, host, settings)) as CanvasRenderingContext2D;
    }

    /// <summary>HTML §4.12.5: the bitmap size the <c>width</c> and
    /// <c>height</c> attributes give, 300 by 150 when absent or invalid.</summary>
    public static (int Width, int Height) SizeOf(Element canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        return (Dimension(canvas.GetAttribute("width"), 300), Dimension(canvas.GetAttribute("height"), 150));
    }

    public DecodedImage? Snapshot() => Surface?.Snapshot();

    public void ResetToSizeAttributes()
    {
        (BitmapWidth, BitmapHeight) = SizeOf(Canvas);
        _surface = null;
        ResetState();
    }

    public bool IsContextLost() => false;

    public void Save() => _stack.Push(_state);

    public void Restore()
    {
        if (_stack.Count > 0)
        {
            _state = _stack.Pop();
        }
    }

    public void Reset()
    {
        _surface?.ClearAll();
        ResetState();
        Changed();
    }

    public DomMatrix GetTransform()
    {
        var m = _state.Transform;
        return AbstractMatrix.TryFromSequence([m.A, m.B, m.C, m.D, m.E, m.F], out var matrix)
            ? new DomMatrix(matrix)
            : throw new InvalidOperationException("A six-element sequence is always a matrix.");
    }

    public void Scale(double x, double y) => Transform(x, 0, 0, y, 0, 0);

    public void Rotate(double angle)
    {
        if (double.IsFinite(angle))
        {
            Transform(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), 0, 0);
        }
    }

    public void Translate(double x, double y) => Transform(1, 0, 0, 1, x, y);

    public void Transform(double a, double b, double c, double d, double e, double f)
    {
        var matrix = new CanvasMatrix(a, b, c, d, e, f);
        if (matrix.IsFinite)
        {
            _state = _state with { Transform = _state.Transform.Multiply(matrix) };
        }
    }

    public void SetTransform(double a, double b, double c, double d, double e, double f) => SetTransform(new CanvasMatrix(a, b, c, d, e, f));

    /// <summary>Replaces the current transform. A matrix with a non-finite element is ignored.</summary>
    public void SetTransform(CanvasMatrix transform)
    {
        if (transform.IsFinite)
        {
            _state = _state with { Transform = transform };
        }
    }

    public void ResetTransform() => _state = _state with { Transform = CanvasMatrix.Identity };

    public double GlobalAlpha
    {
        get => _state.GlobalAlpha;
        set
        {
            if (value is >= 0 and <= 1)
            {
                _state = _state with { GlobalAlpha = value };
            }
        }
    }

    public string GlobalCompositeOperation
    {
        get => _state.CompositeName;
        set
        {
            if (CompositeOperations.TryGetValue(value, out var operation))
            {
                _state = _state with { Composite = operation, CompositeName = value };
            }
        }
    }

    public bool ImageSmoothingEnabled
    {
        get => _state.ImageSmoothingEnabled;
        set => _state = _state with { ImageSmoothingEnabled = value };
    }

    public ImageSmoothingQuality ImageSmoothingQuality
    {
        get => _state.ImageSmoothingQuality;
        set => _state = _state with { ImageSmoothingQuality = value };
    }

    public CanvasStyle StrokeStyle => _state.StrokeStyle;

    public CanvasStyle FillStyle => _state.FillStyle;

    /// <summary>Sets the stroke style from a CSS color; a value that does not parse is ignored.</summary>
    public void SetStrokeStyle(string color)
    {
        if (CanvasCssSyntax.TryParseColor(color, CurrentColor, out var parsed))
        {
            _state = _state with { StrokeStyle = new CanvasColorStyle(parsed) };
        }
    }

    public void SetStrokeStyle(CanvasGradient gradient) => _state = _state with { StrokeStyle = new CanvasGradientStyle(gradient) };

    public void SetStrokeStyle(CanvasPattern pattern)
    {
        OriginClean &= pattern.OriginClean;
        _state = _state with { StrokeStyle = new CanvasPatternStyle(pattern) };
    }

    /// <summary>Sets the fill style from a CSS color; a value that does not parse is ignored.</summary>
    public void SetFillStyle(string color)
    {
        if (CanvasCssSyntax.TryParseColor(color, CurrentColor, out var parsed))
        {
            _state = _state with { FillStyle = new CanvasColorStyle(parsed) };
        }
    }

    public void SetFillStyle(CanvasGradient gradient) => _state = _state with { FillStyle = new CanvasGradientStyle(gradient) };

    public void SetFillStyle(CanvasPattern pattern)
    {
        OriginClean &= pattern.OriginClean;
        _state = _state with { FillStyle = new CanvasPatternStyle(pattern) };
    }

    public CanvasGradient CreateLinearGradient(double x0, double y0, double x1, double y1) => CanvasGradient.Linear(x0, y0, x1, y1);

    public CanvasGradient CreateRadialGradient(double x0, double y0, double r0, double x1, double y1, double r1) =>
        CanvasGradient.Radial(x0, y0, r0, x1, y1, r1);

    public CanvasGradient CreateConicGradient(double startAngle, double x, double y) => CanvasGradient.Conic(startAngle, x, y);

    /// <summary>
    /// HTML §4.12.5.1.8 <c>createPattern</c>. Returns null while the image is
    /// not available. Throws <c>InvalidStateError</c> for a broken image or a
    /// canvas without pixels, and <c>SyntaxError</c> for an unknown repetition.
    /// </summary>
    public CanvasPattern? CreatePattern(Element image, string repetition)
    {
        ArgumentNullException.ThrowIfNull(repetition);
        if (ResolveImage(image) is not { } source)
        {
            return null;
        }

        var (repeatX, repeatY) = repetition switch
        {
            "" or "repeat" => (true, true),
            "repeat-x" => (true, false),
            "repeat-y" => (false, true),
            "no-repeat" => (false, false),
            _ => throw DomException.Create("SyntaxError", $"'{repetition}' is not a pattern repetition."),
        };
        return new CanvasPattern(source.Image, repeatX, repeatY, source.OriginClean);
    }

    public double ShadowOffsetX
    {
        get => _state.ShadowOffsetX;
        set
        {
            if (double.IsFinite(value))
            {
                _state = _state with { ShadowOffsetX = value };
            }
        }
    }

    public double ShadowOffsetY
    {
        get => _state.ShadowOffsetY;
        set
        {
            if (double.IsFinite(value))
            {
                _state = _state with { ShadowOffsetY = value };
            }
        }
    }

    public double ShadowBlur
    {
        get => _state.ShadowBlur;
        set
        {
            if (double.IsFinite(value) && value >= 0)
            {
                _state = _state with { ShadowBlur = value };
            }
        }
    }

    public string ShadowColor
    {
        get => CanvasCssSyntax.SerializeColor(_state.ShadowColor);
        set
        {
            if (CanvasCssSyntax.TryParseColor(value, CurrentColor, out var parsed))
            {
                _state = _state with { ShadowColor = parsed };
            }
        }
    }

    public void ClearRect(double x, double y, double w, double h)
    {
        if (!Finite(x, y, w, h) || Surface is not { } surface)
        {
            return;
        }

        surface.Clear(RectPath(x, y, w, h), _state.Clip);
        Changed();
    }

    public void FillRect(double x, double y, double w, double h)
    {
        if (!Finite(x, y, w, h) || w == 0 || h == 0)
        {
            return;
        }

        FillDevice(RectPath(x, y, w, h), CanvasFillRule.Nonzero);
    }

    public void StrokeRect(double x, double y, double w, double h)
    {
        if (!Finite(x, y, w, h) || (w == 0 && h == 0))
        {
            return;
        }

        var builder = new CanvasPathBuilder();
        if (w == 0 || h == 0)
        {
            builder.MoveTo(x, y, _state.Transform);
            builder.LineTo(x + w, y + h, _state.Transform);
        }
        else
        {
            builder.Rect(x, y, w, h, _state.Transform);
        }

        StrokeDevice(builder.Path);
    }

    public void BeginPath() => _path.Clear();

    public void Fill(CanvasFillRule fillRule) => FillDevice(_path.Path, fillRule);

    public void Fill(Path2D path, CanvasFillRule fillRule)
    {
        ArgumentNullException.ThrowIfNull(path);
        FillDevice(path.Builder.Path.Transformed(_state.Transform), fillRule);
    }

    public void Stroke() => StrokeDevice(_path.Path);

    public void Stroke(Path2D path)
    {
        ArgumentNullException.ThrowIfNull(path);
        StrokeDevice(path.Builder.Path.Transformed(_state.Transform));
    }

    public void Clip(CanvasFillRule fillRule) => ClipDevice(_path.Path, fillRule);

    public void Clip(Path2D path, CanvasFillRule fillRule)
    {
        ArgumentNullException.ThrowIfNull(path);
        ClipDevice(path.Builder.Path.Transformed(_state.Transform), fillRule);
    }

    /// <summary>Whether the canvas point (x, y), untouched by the current
    /// transform, is inside the current default path.</summary>
    public bool IsPointInPath(double x, double y, CanvasFillRule fillRule) =>
        double.IsFinite(x) && double.IsFinite(y) && _path.Path.Contains(x, y, fillRule);

    public bool IsPointInPath(Path2D path, double x, double y, CanvasFillRule fillRule)
    {
        ArgumentNullException.ThrowIfNull(path);
        return double.IsFinite(x) && double.IsFinite(y) && path.Builder.Path.Transformed(_state.Transform).Contains(x, y, fillRule);
    }

    public bool IsPointInStroke(double x, double y) =>
        double.IsFinite(x) && double.IsFinite(y) && _host.Rasterizer.StrokeContains(_path.Path, StrokeStyleState(), _state.Transform, x, y);

    public bool IsPointInStroke(Path2D path, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(path);
        return double.IsFinite(x) && double.IsFinite(y)
            && _host.Rasterizer.StrokeContains(path.Builder.Path.Transformed(_state.Transform), StrokeStyleState(), _state.Transform, x, y);
    }

    public void FillText(string text, double x, double y, double? maxWidth) => DrawText(text, x, y, maxWidth, stroke: false);

    public void StrokeText(string text, double x, double y, double? maxWidth) => DrawText(text, x, y, maxWidth, stroke: true);

    public TextMetrics MeasureText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var prepared = PrepareText(text);
        var measure = Measure(prepared);
        var offset = BaselineOffset(measure);
        var anchor = AnchorOffset(measure.Advance);
        return new TextMetrics
        {
            Width = measure.Advance,
            ActualBoundingBoxLeft = measure.InkLeft + anchor,
            ActualBoundingBoxRight = measure.InkRight - anchor,
            FontBoundingBoxAscent = measure.FontAscent - offset,
            FontBoundingBoxDescent = measure.FontDescent + offset,
            ActualBoundingBoxAscent = measure.InkAscent - offset,
            ActualBoundingBoxDescent = measure.InkDescent + offset,
            EmHeightAscent = measure.EmAscent - offset,
            EmHeightDescent = measure.EmDescent + offset,
            HangingBaseline = measure.HangingBaseline - offset,
            AlphabeticBaseline = -offset,
            IdeographicBaseline = -measure.IdeographicBaseline - offset,
        };
    }

    public void DrawImage(Element image, double dx, double dy)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || ResolveImage(image) is not { } source)
        {
            return;
        }

        var (width, height) = (source.Image.IntrinsicWidth, source.Image.IntrinsicHeight);
        DrawImageRect(source, new CanvasRect(0, 0, width, height), new CanvasRect(dx, dy, width, height));
    }

    public void DrawImage(Element image, double dx, double dy, double dw, double dh)
    {
        if (!Finite(dx, dy, dw, dh) || ResolveImage(image) is not { } source)
        {
            return;
        }

        DrawImageRect(source, new CanvasRect(0, 0, source.Image.IntrinsicWidth, source.Image.IntrinsicHeight), new CanvasRect(dx, dy, dw, dh));
    }

    public void DrawImage(Element image, double sx, double sy, double sw, double sh, double dx, double dy, double dw, double dh)
    {
        if (!Finite(sx, sy, sw, sh) || !Finite(dx, dy, dw, dh) || ResolveImage(image) is not { } source)
        {
            return;
        }

        DrawImageRect(source, new CanvasRect(sx, sy, sw, sh), new CanvasRect(dx, dy, dw, dh));
    }

    /// <summary>New transparent pixels of |sw| by |sh|.</summary>
    public ImageData CreateImageData(long sw, long sh, PredefinedColorSpace? colorSpace) =>
        ImageData.Create(Math.Abs(sw), Math.Abs(sh), colorSpace ?? PredefinedColorSpace.Srgb);

    public ImageData CreateImageData(ImageData imageData)
    {
        ArgumentNullException.ThrowIfNull(imageData);
        return ImageData.Create(imageData.Width, imageData.Height, imageData.ColorSpace);
    }

    /// <summary>
    /// HTML §4.12.5.1.17 <c>getImageData</c>. Pixels outside the bitmap are
    /// transparent black. Throws <c>IndexSizeError</c> for a zero side and
    /// <c>SecurityError</c> once content from another origin was drawn.
    /// </summary>
    public ImageData GetImageData(long sx, long sy, long sw, long sh)
    {
        if (sw == 0 || sh == 0)
        {
            throw DomException.Create("IndexSizeError", "The width and height must not be zero.");
        }

        if (!OriginClean)
        {
            throw DomException.Create("SecurityError", "The canvas holds content from another origin.");
        }

        if (sw < 0)
        {
            sx += sw;
            sw = -sw;
        }

        if (sh < 0)
        {
            sy += sh;
            sh = -sh;
        }

        var result = ImageData.Create(sw, sh, PredefinedColorSpace.Srgb);
        if (Surface is { } surface && sx < BitmapWidth && sy < BitmapHeight && sx + sw > 0 && sy + sh > 0)
        {
            surface.ReadPixels((int)sx, (int)sy, (int)sw, (int)sh, result.Pixels);
        }

        return result;
    }

    public void PutImageData(ImageData imageData, long dx, long dy) =>
        PutImageData(imageData, dx, dy, 0, 0, imageData?.Width ?? 0, imageData?.Height ?? 0);

    /// <summary>HTML §4.12.5.1.17 <c>putImageData</c>: copies the dirty
    /// rectangle of the image data to the bitmap without compositing.
    /// Throws <c>InvalidStateError</c> when script detached the data.</summary>
    public void PutImageData(ImageData imageData, long dx, long dy, long dirtyX, long dirtyY, long dirtyWidth, long dirtyHeight)
    {
        ArgumentNullException.ThrowIfNull(imageData);
        var pixels = imageData.Pixels;
        if (pixels.Length < imageData.Width * imageData.Height * 4)
        {
            throw DomException.Create("InvalidStateError", "The image data's buffer is detached.");
        }

        if (dirtyWidth < 0)
        {
            dirtyX += dirtyWidth;
            dirtyWidth = -dirtyWidth;
        }

        if (dirtyHeight < 0)
        {
            dirtyY += dirtyHeight;
            dirtyHeight = -dirtyHeight;
        }

        if (dirtyX < 0)
        {
            dirtyWidth += dirtyX;
            dirtyX = 0;
        }

        if (dirtyY < 0)
        {
            dirtyHeight += dirtyY;
            dirtyY = 0;
        }

        dirtyWidth = Math.Min(dirtyWidth, imageData.Width - dirtyX);
        dirtyHeight = Math.Min(dirtyHeight, imageData.Height - dirtyY);

        // Clip the destination to the bitmap.
        var left = Math.Max(dx + dirtyX, 0);
        var top = Math.Max(dy + dirtyY, 0);
        var right = Math.Min(dx + dirtyX + dirtyWidth, BitmapWidth);
        var bottom = Math.Min(dy + dirtyY + dirtyHeight, BitmapHeight);
        if (right <= left || bottom <= top || Surface is not { } surface)
        {
            return;
        }

        var sourceX = left - dx;
        var sourceY = top - dy;
        var stride = imageData.Width * 4;
        surface.WritePixels((int)left, (int)top, (int)(right - left), (int)(bottom - top),
            pixels[(int)((sourceY * imageData.Width + sourceX) * 4)..], stride);
        Changed();
    }

    public double LineWidth
    {
        get => _state.LineWidth;
        set
        {
            if (double.IsFinite(value) && value > 0)
            {
                _state = _state with { LineWidth = value };
            }
        }
    }

    public CanvasLineCap LineCap
    {
        get => _state.LineCap;
        set => _state = _state with { LineCap = value };
    }

    public CanvasLineJoin LineJoin
    {
        get => _state.LineJoin;
        set => _state = _state with { LineJoin = value };
    }

    public double MiterLimit
    {
        get => _state.MiterLimit;
        set
        {
            if (double.IsFinite(value) && value > 0)
            {
                _state = _state with { MiterLimit = value };
            }
        }
    }

    /// <summary>HTML §4.12.5.1.5: a list with a negative or non-finite value
    /// is ignored, and an odd list repeats once.</summary>
    public void SetLineDash(IReadOnlyList<double> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        foreach (var segment in segments)
        {
            if (!double.IsFinite(segment) || segment < 0)
            {
                return;
            }
        }

        double[] dash = segments.Count % 2 == 1 ? [.. segments, .. segments] : [.. segments];
        _state = _state with { Dash = dash };
    }

    public IReadOnlyList<double> GetLineDash() => [.. _state.Dash];

    public double LineDashOffset
    {
        get => _state.DashOffset;
        set
        {
            if (double.IsFinite(value))
            {
                _state = _state with { DashOffset = value };
            }
        }
    }

    public string Font
    {
        get => _state.Font.Serialized;
        set
        {
            if (CanvasCssSyntax.ParseFont(value, FontBase) is { } font)
            {
                _state = _state with { Font = font };
            }
        }
    }

    public CanvasTextAlign TextAlign
    {
        get => _state.TextAlign;
        set => _state = _state with { TextAlign = value };
    }

    public CanvasTextBaseline TextBaseline
    {
        get => _state.TextBaseline;
        set => _state = _state with { TextBaseline = value };
    }

    public CanvasDirection Direction
    {
        get => _state.Direction;
        set => _state = _state with { Direction = value };
    }

    public string LetterSpacing
    {
        get => _state.LetterSpacing.Serialized;
        set
        {
            if (CanvasCssSyntax.ParseSpacing(value, _state.Font.Font.SizePx) is { } spacing)
            {
                _state = _state with { LetterSpacing = spacing };
            }
        }
    }

    public CanvasFontKerning FontKerning
    {
        get => _state.FontKerning;
        set => _state = _state with { FontKerning = value };
    }

    /// <summary>A rendering hint; every value renders with the same outlines.</summary>
    public CanvasTextRendering TextRendering
    {
        get => _state.TextRendering;
        set => _state = _state with { TextRendering = value };
    }

    public void ClosePath() => _path.ClosePath();

    public void MoveTo(double x, double y) => _path.MoveTo(x, y, _state.Transform);

    public void LineTo(double x, double y) => _path.LineTo(x, y, _state.Transform);

    public void QuadraticCurveTo(double cpx, double cpy, double x, double y) => _path.QuadraticCurveTo(cpx, cpy, x, y, _state.Transform);

    public void BezierCurveTo(double cp1x, double cp1y, double cp2x, double cp2y, double x, double y) =>
        _path.BezierCurveTo(cp1x, cp1y, cp2x, cp2y, x, y, _state.Transform);

    public void ArcTo(double x1, double y1, double x2, double y2, double radius) => _path.ArcTo(x1, y1, x2, y2, radius, _state.Transform);

    public void Rect(double x, double y, double w, double h) => _path.Rect(x, y, w, h, _state.Transform);

    public void RoundRect(double x, double y, double w, double h, IReadOnlyList<CanvasCornerRadius> radii) =>
        _path.RoundRect(x, y, w, h, radii, _state.Transform);

    public void Arc(double x, double y, double radius, double startAngle, double endAngle, bool counterclockwise) =>
        _path.Arc(x, y, radius, startAngle, endAngle, counterclockwise, _state.Transform);

    public void Ellipse(double x, double y, double radiusX, double radiusY, double rotation, double startAngle, double endAngle, bool counterclockwise) =>
        _path.Ellipse(x, y, radiusX, radiusY, rotation, startAngle, endAngle, counterclockwise, _state.Transform);

    /// <summary>
    /// HTML §4.12.5 <c>toDataURL</c> for <paramref name="canvas"/>: the
    /// bitmap encoded as PNG, or as JPEG or WebP when <paramref name="type"/>
    /// names one. A canvas without pixels gives <c>data:,</c>. Throws
    /// <c>SecurityError</c> once content from another origin was drawn.
    /// </summary>
    public static string ToDataUrl(Element canvas, CanvasHost host, string type, double? quality)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (Encode(canvas, host, type, quality) is not { } encoded)
        {
            return "data:,";
        }

        return $"data:{encoded.MimeType};base64,{Convert.ToBase64String(encoded.Bytes)}";
    }

    /// <summary>The bitmap of <paramref name="canvas"/> encoded as <c>toBlob</c>
    /// does, or null for a canvas without pixels. Throws <c>SecurityError</c>
    /// once content from another origin was drawn.</summary>
    public static (byte[] Bytes, string MimeType)? Encode(Element canvas, CanvasHost host, string type, double? quality)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(type);
        var context = CanvasElements.ContextOf(canvas) as CanvasRenderingContext2D;
        if (context is { OriginClean: false })
        {
            throw DomException.Create("SecurityError", "The canvas holds content from another origin.");
        }

        var (width, height) = context is null ? SizeOf(canvas) : (context.BitmapWidth, context.BitmapHeight);
        if (!IsDrawableSize(width, height))
        {
            return null;
        }

        var image = context?.Snapshot() ?? DecodedImage.FromBuffer(width, height, new byte[width * height * 4]);
        var (format, mimeType) = type.ToLowerInvariant() switch
        {
            "image/jpeg" => (CanvasImageFormat.Jpeg, "image/jpeg"),
            "image/webp" => (CanvasImageFormat.Webp, "image/webp"),
            _ => (CanvasImageFormat.Png, "image/png"),
        };
        return (host.Rasterizer.Encode(image, format, quality), mimeType);
    }

    private ICanvasSurface? Surface
    {
        get
        {
            if (_surface is null && IsDrawableSize(BitmapWidth, BitmapHeight))
            {
                _surface = _host.Rasterizer.CreateSurface(BitmapWidth, BitmapHeight, opaque: !Settings.Alpha);
            }

            return _surface;
        }
    }

    private static bool IsDrawableSize(int width, int height) =>
        width > 0 && height > 0 && width <= MaxSide && height <= MaxSide && (long)width * height <= ImageData.MaxPixels;

    private void ResetState()
    {
        _state = new DrawingState();
        _stack.Clear();
        _path.Clear();
    }

    private void Changed() => CanvasElements.NoteContentChanged(Canvas);

    private CanvasPath RectPath(double x, double y, double w, double h)
    {
        var builder = new CanvasPathBuilder();
        builder.Rect(x, y, w, h, _state.Transform);
        return builder.Path;
    }

    private void FillDevice(CanvasPath path, CanvasFillRule rule)
    {
        if (Surface is not { } surface)
        {
            return;
        }

        surface.Fill(path, rule, _state.FillStyle.ToPaint(), DrawState());
        Changed();
    }

    private void StrokeDevice(CanvasPath path)
    {
        if (Surface is not { } surface)
        {
            return;
        }

        surface.Stroke(path, StrokeStyleState(), _state.StrokeStyle.ToPaint(), DrawState());
        Changed();
    }

    private void ClipDevice(CanvasPath path, CanvasFillRule rule)
    {
        if (Surface is not { } surface)
        {
            return;
        }

        _state = _state with { Clip = surface.IntersectClip(_state.Clip, path, rule) };
    }

    private CanvasStrokeStyle StrokeStyleState() => new(_state.LineWidth, _state.LineCap, _state.LineJoin, _state.MiterLimit)
    {
        Dash = _state.Dash,
        DashOffset = _state.DashOffset,
    };

    private CanvasDrawState DrawState() => new(_state.Transform, _state.GlobalAlpha, _state.Composite)
    {
        Shadow = new CanvasShadow(_state.ShadowColor, _state.ShadowOffsetX, _state.ShadowOffsetY, _state.ShadowBlur),
        Clip = _state.Clip,
        ImageFilter = _state.ImageSmoothingEnabled ? CanvasImageFilter.Smooth : CanvasImageFilter.Nearest,
    };

    // HTML §4.12.5.1.4: style values resolve against the canvas element's
    // computed style while it is connected, else as for a canvas without one.
    private CanvasElementStyle? ElementStyle() => Canvas.IsConnected ? _host.StyleOf?.Invoke(Canvas) : null;

    private CanvasColor CurrentColor() => ElementStyle()?.Color ?? CanvasColor.Black;

    private CanvasFontBase FontBase() => ElementStyle() is { } style
        ? new CanvasFontBase(style.FontSizePx, style.RootFontSizePx)
        : CanvasFontBase.Default;

    private bool RightToLeft() => _state.Direction switch
    {
        CanvasDirection.Rtl => true,
        CanvasDirection.Ltr => false,
        _ => ElementStyle()?.RightToLeft ?? false,
    };

    // HTML §4.12.5.1.15 "check the usability of the image argument": a broken
    // image or a canvas without pixels throws, and an image that is not yet
    // decoded or has no area gives null, which draws nothing.
    private CanvasImage? ResolveImage(Element image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!CanvasElements.IsCanvas(image))
        {
            if (!HasImageSource(image))
            {
                throw DomException.Create("InvalidStateError", "The image is in the broken state.");
            }

            return _host.ResolveImage(image) switch
            {
                CanvasImageState.Available { Image: var available } when available.Image.IntrinsicWidth > 0 && available.Image.IntrinsicHeight > 0 => available,
                CanvasImageState.Broken => throw DomException.Create("InvalidStateError", "The image is in the broken state."),
                _ => null,
            };
        }

        var source = CanvasElements.ContextOf(image) as CanvasRenderingContext2D;
        var (width, height) = source is null ? SizeOf(image) : (source.BitmapWidth, source.BitmapHeight);
        if (width == 0 || height == 0)
        {
            throw DomException.Create("InvalidStateError", "The source canvas has no pixels.");
        }

        if (!IsDrawableSize(width, height))
        {
            return null;
        }

        var bitmap = source?.Snapshot() ?? DecodedImage.FromBuffer(width, height, new byte[width * height * 4]);
        return new CanvasImage(bitmap, source?.OriginClean ?? true);
    }

    // HTML §4.8.4.3.4 "update the image data": an <img> without a src or
    // srcset selects no source, which puts it in the broken state.
    private static bool HasImageSource(Element image) =>
        !string.IsNullOrEmpty(image.GetAttribute("src")) || !string.IsNullOrWhiteSpace(image.GetAttribute("srcset"));

    // HTML §4.12.5.1.16: a source rectangle with negative sides is flipped,
    // then clipped to the image with the destination clipped in proportion.
    private void DrawImageRect(CanvasImage source, CanvasRect from, CanvasRect to)
    {
        from = Normalize(from);
        to = Normalize(to);
        if (from.Width == 0 || from.Height == 0 || to.Width == 0 || to.Height == 0)
        {
            return;
        }

        var image = source.Image;
        var scaleX = to.Width / from.Width;
        var scaleY = to.Height / from.Height;
        var left = Math.Max(from.X, 0);
        var top = Math.Max(from.Y, 0);
        var right = Math.Min(from.X + from.Width, image.IntrinsicWidth);
        var bottom = Math.Min(from.Y + from.Height, image.IntrinsicHeight);
        if (right <= left || bottom <= top)
        {
            return;
        }

        var clippedTo = new CanvasRect(to.X + (left - from.X) * scaleX, to.Y + (top - from.Y) * scaleY,
            (right - left) * scaleX, (bottom - top) * scaleY);
        OriginClean &= source.OriginClean;
        if (Surface is not { } surface)
        {
            return;
        }

        // Source coordinates are in natural pixels. A decoder may keep fewer.
        var bufferX = (double)image.Width / image.IntrinsicWidth;
        var bufferY = (double)image.Height / image.IntrinsicHeight;
        surface.DrawImage(image, new CanvasRect(left * bufferX, top * bufferY, (right - left) * bufferX, (bottom - top) * bufferY), clippedTo, DrawState());
        Changed();
    }

    private static CanvasRect Normalize(CanvasRect rect)
    {
        var (x, y, w, h) = (rect.X, rect.Y, rect.Width, rect.Height);
        if (w < 0)
        {
            x += w;
            w = -w;
        }

        if (h < 0)
        {
            y += h;
            h = -h;
        }

        return new CanvasRect(x, y, w, h);
    }

    // HTML §4.12.5.1.10 "text preparation": ASCII whitespace becomes spaces.
    private PreparedText PrepareText(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is '\t' or '\n' or '\f' or '\r')
            {
                chars[i] = ' ';
            }
        }

        var rightToLeft = RightToLeft();
        var options = new CanvasTextOptions(rightToLeft, _state.LetterSpacing.Pixels, WordSpacing: 0,
            Kerning: _state.FontKerning != CanvasFontKerning.None);
        return new PreparedText(new string(chars), _state.Font.Font, options);
    }

    private CanvasTextMeasure Measure(PreparedText text) => text.Font.SizePx > 0
        ? _host.Rasterizer.MeasureText(text.Text, text.Font, text.Options)
        : new CanvasTextMeasure
        {
            Advance = 0,
            InkLeft = 0,
            InkRight = 0,
            InkAscent = 0,
            InkDescent = 0,
            FontAscent = 0,
            FontDescent = 0,
            EmAscent = 0,
            EmDescent = 0,
            HangingBaseline = 0,
            IdeographicBaseline = 0,
        };

    // How far the textBaseline sits above the alphabetic baseline.
    private double BaselineOffset(CanvasTextMeasure measure) => _state.TextBaseline switch
    {
        CanvasTextBaseline.Top => measure.EmAscent,
        CanvasTextBaseline.Hanging => measure.HangingBaseline,
        CanvasTextBaseline.Middle => (measure.EmAscent - measure.EmDescent) / 2,
        CanvasTextBaseline.Ideographic => -measure.IdeographicBaseline,
        CanvasTextBaseline.Bottom => -measure.EmDescent,
        _ => 0,
    };

    // How far the alignment point sits right of the text's left edge.
    private double AnchorOffset(double width)
    {
        var rightToLeft = RightToLeft();
        return _state.TextAlign switch
        {
            CanvasTextAlign.Right => width,
            CanvasTextAlign.Center => width / 2,
            CanvasTextAlign.Start when rightToLeft => width,
            CanvasTextAlign.End when !rightToLeft => width,
            _ => 0,
        };
    }

    private void DrawText(string text, double x, double y, double? maxWidth, bool stroke)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!double.IsFinite(x) || !double.IsFinite(y) || maxWidth is { } limit && !(limit > 0))
        {
            return;
        }

        var prepared = PrepareText(text);
        if (prepared.Font.SizePx <= 0 || Surface is not { } surface)
        {
            return;
        }

        var measure = Measure(prepared);
        var scaleX = maxWidth is { } max && measure.Advance > max ? max / measure.Advance : 1;
        var left = x - AnchorOffset(measure.Advance) * scaleX;
        var run = new CanvasTextRun(prepared.Text, prepared.Font, prepared.Options, left, y + BaselineOffset(measure), scaleX);
        if (stroke)
        {
            surface.StrokeText(run, StrokeStyleState(), _state.StrokeStyle.ToPaint(), DrawState());
        }
        else
        {
            surface.FillText(run, _state.FillStyle.ToPaint(), DrawState());
        }

        Changed();
    }

    private static bool Finite(double a, double b, double c, double d) =>
        double.IsFinite(a) && double.IsFinite(b) && double.IsFinite(c) && double.IsFinite(d);

    // HTML §2.3.4.2 "rules for parsing non-negative integers", limited to
    // the values a reflected unsigned long can hold.
    private static int Dimension(string? value, int fallback)
    {
        if (value is null)
        {
            return fallback;
        }

        var span = value.AsSpan().TrimStart(" \t\n\f\r");
        if (span.Length > 0 && span[0] == '+')
        {
            span = span[1..];
        }

        long result = 0;
        var digits = 0;
        while (digits < span.Length && char.IsAsciiDigit(span[digits]))
        {
            result = result * 10 + (span[digits] - '0');
            if (result > int.MaxValue)
            {
                return fallback;
            }

            digits++;
        }

        return digits == 0 ? fallback : (int)result;
    }

    private sealed record PreparedText(string Text, CanvasFont Font, CanvasTextOptions Options);

    private sealed record DrawingState
    {
        public CanvasMatrix Transform { get; init; } = CanvasMatrix.Identity;

        public CanvasClip? Clip { get; init; }

        public CanvasStyle FillStyle { get; init; } = new CanvasColorStyle(CanvasColor.Black);

        public CanvasStyle StrokeStyle { get; init; } = new CanvasColorStyle(CanvasColor.Black);

        public double GlobalAlpha { get; init; } = 1;

        public CanvasCompositeOperation Composite { get; init; } = CanvasCompositeOperation.SourceOver;

        public string CompositeName { get; init; } = "source-over";

        public bool ImageSmoothingEnabled { get; init; } = true;

        public ImageSmoothingQuality ImageSmoothingQuality { get; init; } = ImageSmoothingQuality.Low;

        public double LineWidth { get; init; } = 1;

        public CanvasLineCap LineCap { get; init; } = CanvasLineCap.Butt;

        public CanvasLineJoin LineJoin { get; init; } = CanvasLineJoin.Miter;

        public double MiterLimit { get; init; } = 10;

        public IReadOnlyList<double> Dash { get; init; } = [];

        public double DashOffset { get; init; }

        public double ShadowOffsetX { get; init; }

        public double ShadowOffsetY { get; init; }

        public double ShadowBlur { get; init; }

        public CanvasColor ShadowColor { get; init; } = CanvasColor.TransparentBlack;

        public CanvasFontValue Font { get; init; } = CanvasFontValue.Default;

        public CanvasTextAlign TextAlign { get; init; } = CanvasTextAlign.Start;

        public CanvasTextBaseline TextBaseline { get; init; } = CanvasTextBaseline.Alphabetic;

        public CanvasDirection Direction { get; init; } = CanvasDirection.Inherit;

        public CanvasSpacingValue LetterSpacing { get; init; } = CanvasSpacingValue.Zero;

        public CanvasFontKerning FontKerning { get; init; } = CanvasFontKerning.Auto;

        public CanvasTextRendering TextRendering { get; init; } = CanvasTextRendering.Auto;
    }
}
