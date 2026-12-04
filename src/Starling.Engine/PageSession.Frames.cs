// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;
using Starling.Dom;
using Starling.Paint;

namespace Starling.Engine;

public sealed partial class PageSession
{
    private FrameInputs? _renderedInputs;

    // The inputs of the last layout this session ran. A load's own layout does not count: it runs
    // without a frame clock and records no starting values for transitions, so the first advance
    // on a new document lays it out again.
    private FrameInputs? _laidOutInputs;

    /// <summary>
    /// Sets device pixels per CSS pixel. Layout and input stay in CSS pixels. Works before the first
    /// navigation; a loaded page sees the new <c>window.devicePixelRatio</c> at once.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not finite and positive, or the frame would be too large.</exception>
    public Task<PageState> SetDeviceScaleAsync(double scale, CancellationToken ct = default)
        => ReadAsync(() =>
        {
            ValidateFrame(_options.Viewport, scale);
            _options = _options with { DeviceScaleFactor = scale };
            _page?.Scripting?.SetDevicePixelRatio(scale);
            return State();
        }, ct);

    /// <summary>The size <see cref="RenderAsync"/> will return, without painting. Works before the first navigation.</summary>
    public Task<FramePixelSize> GetFrameSizeAsync(CancellationToken ct = default)
        => ReadAsync(FrameSize, ct);

    /// <summary>
    /// False only when the next <see cref="RenderAsync"/> would return the same pixels as the last one.
    /// True after a navigation, resize, scale change, scroll, focus or hover change, DOM change outside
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
        var frame = _painter.PaintCpuViewport(page.Root,
            new Starling.Layout.Rect(scroll.OffsetX, scroll.OffsetY, page.Viewport.Width, page.Viewport.Height),
            (float)_options.DeviceScaleFactor, page.Images, page.WebFonts, page.ScrollState);
        _renderedInputs = CurrentFrameInputs();
        return frame;
    }

    private FramePixelSize FrameSize()
    {
        var (width, height) = Painter.CpuViewportPixelSize(
            _options.Viewport.Width, _options.Viewport.Height, (float)_options.DeviceScaleFactor);
        return new FramePixelSize(width, height);
    }

    // Everything a CPU frame reads besides the layout tree, which Relayout rebuilds from these.
    // AdvanceAsync lays the page out again only when one of them differs from the last layout.
    private FrameInputs? CurrentFrameInputs()
    {
        if (_page is not { } page)
        {
            return null;
        }

        return new FrameInputs
        {
            Document = page.Document,
            DomVersion = page.Document.RenderInvalidationVersion,
            Scroll = page.ScrollState,
            ScrollVersion = page.ScrollState.OffsetVersion,
            Focused = page.Document.FocusedElement,
            Hovered = _pointerTarget,
            Viewport = _options.Viewport,
            Scale = _options.DeviceScaleFactor,
            FontVersion = page.WebFonts.Version,
            AnimationTimeMs = _engine.HasActiveAnimations(page) ? _frameTimeMs : null,
            ScriptAnimationVersion = page.Style.AnimationEngine.ScriptChangeVersion,
        };
    }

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

    private readonly record struct FrameInputs
    {
        public required Document Document { get; init; }

        public required int DomVersion { get; init; }

        public required Starling.Layout.Scroll.ScrollStateStore Scroll { get; init; }

        public required int ScrollVersion { get; init; }

        public required Element? Focused { get; init; }

        public required Element? Hovered { get; init; }

        public required ViewportSize Viewport { get; init; }

        public required double Scale { get; init; }

        public required int FontVersion { get; init; }

        // Null when nothing animates, so a frame painted mid-animation stays stale until one at rest is painted.
        public required long? AnimationTimeMs { get; init; }

        public required int ScriptAnimationVersion { get; init; }
    }
}

/// <summary>Frame size in device pixels: the viewport's CSS size times the device scale, rounded up.</summary>
public readonly record struct FramePixelSize(int Width, int Height);
