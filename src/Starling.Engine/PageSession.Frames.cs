// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Paint;

namespace Starling.Engine;

public sealed partial class PageSession
{
    private FrameInputs? _renderedInputs;

    // Includes hover changes applied to paint alone. A load's own layout samples no
    // animation or focus styles, so the first advance must still lay it out.
    private LayoutInputs? _styledInputs;

    // The document's LayoutVersionOutsideControlValues when _styledInputs was laid out.
    private int _layoutVersionOutsideControlValues;

    // The selection and DOM state the caret blink restarted at, and when.
    private (EditingSelection Selection, int DomVersion, long StartMs)? _caretBlink;

    // The horizontal scroll of the focused text control's value, kept between frames.
    private (Element Control, double ScrollX)? _controlScroll;

    private RetainedFrame? _retainedFrame;

    // The last animation frame's display list.
    private readonly Paint.DisplayList.RetainedDisplayList _displayList = new();

    // Counts relayouts, which a retained frame's pixels predate when the count moved.
    private int _relayouts;

    // The text controls whose value layout changed in place since the last frame.
    private readonly HashSet<Element> _repaintControls = new(ReferenceEqualityComparer.Instance);

    // [Spec] HTML leaves caret blinking to the user agent; Chrome and Firefox show and hide it every 500 ms.
    private const long CaretBlinkMs = 500;

    /// <summary>
    /// Sets device pixels per CSS pixel. Layout and input stay in CSS pixels. Works before the first
    /// navigation; a loaded page sees the new <c>window.devicePixelRatio</c> and <c>resolution</c> media
    /// feature at once, and its styles cascade again.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not finite and positive, or the frame would be too large.</exception>
    public Task<PageState> SetDeviceScaleAsync(double scale, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidateFrame(_options.Viewport, scale);
            _options = _options with { DeviceScaleFactor = scale };
            _retainedFrame = null;
            if (_page is null)
            {
                return State();
            }

            // Media queries evaluated from the scale change read the new media context.
            Relayout();
            _page.Scripting?.SetDevicePixelRatio(scale);
            Relayout();
            ImageEnvironmentChanged();
            return State();
        }, ct);

    /// <summary>The size <see cref="RenderAsync"/> will return, without painting. Works before the first navigation.</summary>
    public Task<FramePixelSize> GetFrameSizeAsync(CancellationToken ct = default)
        => ReadAsync(FrameSize, ct);

    /// <summary>
    /// False only when the next <see cref="RenderAsync"/> would return the same pixels as the last one.
    /// True after a navigation, resize, scale change, scroll, focus or style-relevant hover change, DOM change outside
    /// unrendered elements such as <c>title</c> and <c>script</c>, or while an animation or transition
    /// runs. An attribute write counts as a DOM change only when
    /// <see cref="Document.AttributeAffectsRendering"/> holds for it. A script that runs every frame
    /// without such a change leaves it false. False before any page has loaded.
    /// </summary>
    public Task<bool> NeedsRenderAsync(CancellationToken ct = default)
        => ReadAsync(() => CurrentFrameInputs() != _renderedInputs, ct);

    private RenderedBitmap PaintFrame()
    {
        var page = RequirePage();
        var scroll = page.ScrollState.Root;
        var viewport = new Starling.Layout.Rect(scroll.OffsetX, scroll.OffsetY, page.Viewport.Width, page.Viewport.Height);
        var scale = (float)_options.DeviceScaleFactor;
        var styleOverride = _hoverPaintStyles.Count == 0 ? null : (Func<Starling.Layout.Box.Box, Starling.Css.Cascade.ComputedStyle?>)HoverPaintStyle;
        var paintStyle = _animationTree ? FrameStyle(styleOverride, page) : styleOverride;
        var editing = ResolveEditingPaint(page);
        var inputs = CurrentFrameInputs()!.Value;
        RenderedBitmap frame;
        byte[]? pixels = null;
        if (_retainedFrame is { } retained && ChangedControlRects(page, retained, inputs) is { } regions
            && RepaintRegions(retained.Pixels))
        {
            pixels = retained.Pixels;
            frame = new RenderedBitmap(retained.Width, retained.Height, pixels.ToArray());
        }
        else if (_animationTree && styleOverride is null && editing is null)
        {
            // A frame whose animations change only transforms, opacities and
            // filters takes the last frame's display list with the new values.
            var changing = page.Style.Compositor.ElementsChangingOnly(Paint.DisplayList.DisplayListBuilder.IsPatchable);
            var builtFrom = (page.DisplayListVersion, page.LayoutVersion, inputs with { Layout = inputs.Layout with { AnimationTimeMs = null } }, viewport);
            frame = _painter.PaintCpuViewport(_displayList, builtFrom, changing, page.Root, viewport, scale, page.Images,
                page.WebFonts, page.ScrollState, page.FrameStyleLookup);
        }
        else
        {
            frame = _painter.PaintCpuViewport(page.Root, viewport, scale, page.Images, page.WebFonts, page.ScrollState,
                paintStyle, editing);
        }

        // Only a frame with a focused text control keeps its pixels, for the keys and blinks that follow.
        if (inputs.Editing.Selection.Control is null)
        {
            _retainedFrame = null;
        }
        else
        {
            if (pixels is null)
            {
                pixels = _retainedFrame?.Pixels is { } kept && kept.Length == frame.Rgba.Length ? kept : new byte[frame.Rgba.Length];
                Buffer.BlockCopy(frame.Rgba, 0, pixels, 0, pixels.Length);
            }

            _retainedFrame = new RetainedFrame(inputs, page.Root, _relayouts, ControlScrollX(inputs.Editing.Selection.Control), frame.Width,
                frame.Height, pixels);
        }

        _repaintControls.Clear();
        _renderedInputs = inputs;
        return frame;

        // A region the painter cannot repaint alone leaves the pixels partly repainted, and the full
        // paint that follows replaces them all.
        bool RepaintRegions(byte[] target)
        {
            foreach (var region in regions)
            {
                if (!_painter.RepaintCpuViewportRegion(page.Root, viewport, scale, page.Images, page.WebFonts, page.ScrollState,
                    paintStyle, editing, target, region))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // The styles an animation frame paints: the override's, else the box's, under the frame's animations.
    private static Func<Starling.Layout.Box.Box, Starling.Css.Cascade.ComputedStyle?> FrameStyle(
        Func<Starling.Layout.Box.Box, Starling.Css.Cascade.ComputedStyle?>? styleOverride, LaidOutPage page)
        => styleOverride is null
            ? page.FrameStyleLookup
            : box => styleOverride(box) is { } style && box is { Element: { } element }
                ? page.Style.Compositor.Sample(element, style)
                : page.FrameStyleLookup(box);

    // The page rects covering every pixel that changed since the retained frame, when only text
    // controls changed: a control whose value changed, or that scrolled, repaints whole, and a control
    // whose selection or caret alone changed repaints the lines of its old and new selection. Null
    // when anything else that paints changed too.
    private List<Starling.Layout.Rect>? ChangedControlRects(LaidOutPage page, RetainedFrame retained, FrameInputs inputs)
    {
        var before = retained.Inputs;
        if (!ReferenceEquals(retained.Root, page.Root) || retained.Relayouts != _relayouts || _styledInputs != inputs.Layout
            || inputs.Layout != (before.Layout with { DomVersion = inputs.Layout.DomVersion })
            || inputs != (before with { Layout = inputs.Layout, ScrollVersion = inputs.ScrollVersion, Editing = inputs.Editing }))
        {
            return null;
        }

        var controls = _repaintControls;
        Element? selected = null;
        if (inputs.Editing != before.Editing)
        {
            if (inputs.Editing.Selection.Document != before.Editing.Selection.Document
                || inputs.Editing.HasFocus != before.Editing.HasFocus
                || inputs.Editing.Selection.Control is not { } control
                || !ReferenceEquals(control, before.Editing.Selection.Control))
            {
                return null;
            }

            if (!controls.Contains(control) && inputs.Editing.Composition == before.Editing.Composition
                && inputs.ScrollVersion == before.ScrollVersion && ControlScrollX(control) == retained.TextScrollX)
            {
                selected = control;
            }

            controls.Add(control);
        }

        if (controls.Count == 0)
        {
            return inputs == before ? [] : null;
        }

        if (!page.ScrollState.MovedOnlyWithin(before.ScrollVersion, controls))
        {
            return null;
        }

        var geometry = new BoxGeometry(page.ScrollState);
        var root = page.ScrollState.Root;
        var rects = new List<Starling.Layout.Rect>();
        var found = 0;
        var pending = new Stack<Starling.Layout.Box.Box>();
        pending.Push(page.Root);
        while (pending.TryPop(out var box))
        {
            if (box.Element is { } element && controls.Contains(element))
            {
                found++;
                foreach (var local in ReferenceEquals(element, selected)
                    ? SelectionLines(page, box, element, before.Editing.Selection, inputs.Editing.Selection)
                    : [WholeBox(box)])
                {
                    var rect = geometry.ToViewport(box, local);
                    rects.Add(new Starling.Layout.Rect(rect.X + root.OffsetX, rect.Y + root.OffsetY, rect.Width, rect.Height));
                }

                continue;
            }

            foreach (var child in box.Children)
            {
                pending.Push(child);
            }
        }

        // A changed control without a box, such as one that stopped rendering, leaves its old pixels unknown.
        return found == controls.Count ? rects : null;
    }

    // The caret may sit on the content edge of a control without padding or border, so rects reach past it.
    private const double RepaintReach = 2;

    private static Starling.Layout.Rect WholeBox(Starling.Layout.Box.Box box)
        => new(-RepaintReach, -RepaintReach, box.Frame.Width + (2 * RepaintReach), box.Frame.Height + (2 * RepaintReach));

    // The full-width bands, in the control's border-box space, of the lines the old and the new
    // selection cover: the highlight and the caret change only there. Overlapping bands merge.
    private static Starling.Layout.Rect[] SelectionLines(LaidOutPage page, Starling.Layout.Box.Box box, Element control,
        EditingSelection before, EditingSelection after)
    {
        // Glyphs and their shadows reach past the line box: by up to a font size, as paint culls them.
        var run = box.TextControl?.Text.Style;
        if (TextControlGeometry.Find(box, control, page.ScrollState) is not { } geometry
            || run?.Get(Starling.Css.Properties.PropertyId.FontSize) is not Starling.Css.Values.CssLength { Unit: Starling.Css.Values.CssLengthUnit.Px } fontSize
            || run.Get(Starling.Css.Properties.PropertyId.TextShadow) is Starling.Css.Values.CssTextShadow { Layers.Count: > 0 })
        {
            return [WholeBox(box)];
        }

        var reach = RepaintReach + fontSize.Value;

        var old = Band(before.ControlStart, before.ControlEnd);
        var now = Band(after.ControlStart, after.ControlEnd);
        return old.Top <= now.Bottom && now.Top <= old.Bottom
            ? [Rect(Math.Min(old.Top, now.Top), Math.Max(old.Bottom, now.Bottom))]
            : [Rect(old.Top, old.Bottom), Rect(now.Top, now.Bottom)];

        (double Top, double Bottom) Band(int start, int end)
        {
            var top = double.PositiveInfinity;
            var bottom = double.NegativeInfinity;
            foreach (var offset in (ReadOnlySpan<int>)[start, end])
            {
                foreach (var affinity in (ReadOnlySpan<CaretAffinity>)[CaretAffinity.Upstream, CaretAffinity.Downstream])
                {
                    var caret = geometry.CaretInBorderBox(offset, affinity, 1);
                    top = Math.Min(top, caret.Y);
                    bottom = Math.Max(bottom, caret.Y + caret.Height);
                }
            }

            return (top - reach, bottom + reach);
        }

        Starling.Layout.Rect Rect(double top, double bottom)
        {
            var whole = WholeBox(box);
            top = Math.Max(top, whole.Y);
            bottom = Math.Min(bottom, whole.Y + whole.Height);
            return new Starling.Layout.Rect(whole.X, top, whole.Width, Math.Max(0, bottom - top));
        }
    }

    // The pixels of the last frame, with what it painted from. A relayout can change any box of a
    // root it keeps, so the frame records the relayout count. The frame owns no shared buffer:
    // callers may change the bitmap a render returns.
    private sealed record RetainedFrame(FrameInputs Inputs, Starling.Layout.Box.BlockBox Root, int Relayouts, double TextScrollX, int Width,
        int Height, byte[] Pixels);

    private Paint.DisplayList.EditingPaint? ResolveEditingPaint(LaidOutPage page)
    {
        var focused = page.Document.FocusedElement;
        var previousScroll = _controlScroll is { } kept && ReferenceEquals(kept.Control, focused) ? kept.ScrollX : 0;
        var editing = EditingPaintResolver.Resolve(page.Root, page.Document, page.Style, page.ScrollState, CaretPhase(page) == true,
            previousScroll);
        _controlScroll = focused is not null && editing?.ControlScroll is { } scroll ? (focused, scroll.ScrollX) : null;
        return editing;
    }

    /// <summary>The focused text control's value scroll for hit testing, or 0.</summary>
    private double ControlScrollX(Element control)
        => _controlScroll is { } kept && ReferenceEquals(kept.Control, control) ? kept.ScrollX : 0;

    /// <summary>Whether the caret blink shows the caret now, or null when no caret can show. The
    /// blink restarts with the caret shown whenever the selection or the document changes.</summary>
    private bool? CaretPhase(LaidOutPage page)
    {
        var document = page.Document;
        var selection = EditingSelection.Of(document);
        if (!selection.Collapsed || document.Editor.IsComposing || !HtmlFocus.HasFocus(document)
            || (EditingHost.ForInput(document) is null && selection.Control is null))
        {
            _caretBlink = null;
            return null;
        }

        var domVersion = document.LayoutInvalidationVersion;
        if (_caretBlink is not { } blink || blink.Selection != selection || blink.DomVersion != domVersion)
        {
            _caretBlink = blink = (selection, domVersion, _frameTimeMs);
        }

        return (_frameTimeMs - blink.StartMs) / CaretBlinkMs % 2 == 0;
    }

    private FramePixelSize FrameSize()
    {
        var (width, height) = Painter.CpuViewportPixelSize(
            _options.Viewport.Width, _options.Viewport.Height, (float)_options.DeviceScaleFactor);
        return new FramePixelSize(width, height);
    }

    private FrameInputs? CurrentFrameInputs()
        => _page is { } page
            ? new FrameInputs(CurrentLayoutInputs(page), page.ScrollState.OffsetVersion, _options.DeviceScaleFactor,
                CanvasElements.ContentVersion(page.Document), FrameSurfaces.ContentVersion(page.Document))
            {
                Editing = new EditingInputs(EditingSelection.Of(page.Document), page.Document.Editor.CompositionRange is { } composition
                    ? (composition.StartOffset, composition.EndOffset) : null, CaretPhase(page), HtmlFocus.HasFocus(page.Document)),
            }
            : null;

    private LayoutInputs CurrentLayoutInputs(LaidOutPage page)
        => new()
        {
            Document = page.Document,
            DomVersion = page.Document.LayoutInvalidationVersion,
            Focused = page.Document.FocusedElement,
            Active = _input.ActiveElement,
            Hovered = _hoverStyleTarget,
            Viewport = _options.Viewport,
            FontVersion = page.WebFonts.Version,
            ImageVersion = page.Images.Version,
            AnimationTimeMs = _engine.HasActiveAnimations(page) ? _frameTimeMs : null,
            ScriptAnimationVersion = page.Style.AnimationEngine.ScriptChangeVersion,
        };

    private static void ValidateFrame(ViewportSize viewport, double scale)
    {
        ValidateViewport(viewport);
        var deviceScale = (float)scale;
        if (!float.IsFinite(deviceScale) || deviceScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The device scale must be finite and positive.");
        }

        var width = Math.Ceiling(viewport.Width * (double)deviceScale);
        var height = Math.Ceiling(viewport.Height * (double)deviceScale);
        if (width * height * 4 > Array.MaxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale,
                $"A {viewport.Width}x{viewport.Height} viewport at this scale exceeds the largest frame buffer.");
        }
    }

    // A canvas drawing changes pixels without changing layout.
    private readonly record struct FrameInputs(LayoutInputs Layout, int ScrollVersion, double DeviceScale, int CanvasVersion, int FrameVersion)
    {
        public required EditingInputs Editing { get; init; }
    }

    // The caret phase is null without a caret, so time alone invalidates a frame only while a caret shows.
    private readonly record struct EditingInputs(EditingSelection Selection, (int Start, int End)? Composition, bool? CaretShown,
        bool HasFocus);

    /// <summary>The document selection and, while a text control has focus, the control's own selection
    /// with the visual line its caret is on.</summary>
    private readonly record struct EditingSelection(SelectionInputs Document, Element? Control, int ControlStart, int ControlEnd)
    {
        public CaretAffinity ControlAffinity { get; init; }

        public bool Collapsed => Control is null ? Document.Collapsed : ControlStart == ControlEnd;

        public static EditingSelection Of(Document document)
            => document.FocusedElement is { } focused && HtmlFormControls.IsTextControl(focused)
                ? new EditingSelection(SelectionInputs.Of(document.Selection), focused, focused.SelectionStart, focused.SelectionEnd)
                {
                    ControlAffinity = HtmlFormControls.SelectionAffinity(focused),
                }
                : new EditingSelection(SelectionInputs.Of(document.Selection), null, 0, 0);
    }

    // Live range edits move the selection without a selection method, so the boundaries are compared too.
    private readonly record struct SelectionInputs(int Version, Node? Start, int StartOffset, Node? End, int EndOffset)
    {
        public bool Collapsed => ReferenceEquals(Start, End) && StartOffset == EndOffset;

        public static SelectionInputs Of(DomSelection selection)
        {
            if (selection.RangeCount == 0)
            {
                return new SelectionInputs(selection.Version, null, 0, null, 0);
            }

            var range = selection.GetRangeAt(0);
            return new SelectionInputs(selection.Version, range.StartContainer, range.StartOffset, range.EndContainer, range.EndOffset);
        }
    }

    private readonly record struct LayoutInputs
    {
        public required Document Document { get; init; }

        public required int DomVersion { get; init; }

        public required Element? Focused { get; init; }

        public required Element? Active { get; init; }

        public required Element? Hovered { get; init; }

        public required ViewportSize Viewport { get; init; }

        public required int FontVersion { get; init; }

        public required int ImageVersion { get; init; }

        // Null when nothing animates, so a frame painted mid-animation stays stale until one at rest is painted.
        public required long? AnimationTimeMs { get; init; }

        public required int ScriptAnimationVersion { get; init; }
    }
}

/// <summary>Frame size in device pixels: the viewport's CSS size times the device scale, rounded up.</summary>
public readonly record struct FramePixelSize(int Width, int Height);
