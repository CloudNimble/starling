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
        var editing = ResolveEditingPaint(page);
        var frame = _painter.PaintCpuViewport(page.Root,
            new Starling.Layout.Rect(scroll.OffsetX, scroll.OffsetY, page.Viewport.Width, page.Viewport.Height),
            (float)_options.DeviceScaleFactor, page.Images, page.WebFonts, page.ScrollState,
            _hoverPaintStyles.Count == 0 ? null : HoverPaintStyle,
            editing);
        _renderedInputs = CurrentFrameInputs();
        return frame;
    }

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
