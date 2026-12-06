// SPDX-License-Identifier: Apache-2.0
using Starling.Common;
using Starling.Css.Cascade;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Layout.Box;

namespace Starling.Engine;

public sealed partial class PageSession
{
    private Element? _hoverStyleTarget;
    private readonly Dictionary<Box, ComputedStyle> _hoverPaintStyles = [];
    private (double X, double Y, int ScrollVersion)? _lastPointerHit;
    private (LaidOutPage Page, Element Element, bool Rendered)? _focusRendered;

    public Task<PageState> ScrollToAsync(double x, double y, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidatePoint(x, y);
            RequirePage().ScrollState.WriteRoot(x, y);
            return State();
        }, ct);

    public Task<PageState> ScrollAsync(double x, double y, double deltaX, double deltaY, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidatePoint(x, y);
            ValidatePoint(deltaX, deltaY);
            var page = RequirePage();
            if (!ScrollController.TryScroll(page.ScrollState, Hit(x, y).Box, deltaX, deltaY, precise: true))
            {
                var root = page.ScrollState.Root;
                page.ScrollState.WriteRoot(root.OffsetX + deltaX, root.OffsetY + deltaY);
            }
            return State();
        }, ct);

    public Task<PageState> FocusAsync(string selector, CancellationToken ct = default)
        => StateAsync(() =>
        {
            _input.Focus(First(selector), FocusTrigger.Keyboard);
            Relayout();
            return State();
        }, ct);

    public Task<PageState> MoveAsync(double x, double y, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidatePoint(x, y);
            var page = RequirePage();
            _lastPointerHit = (x, y, page.ScrollState.OffsetVersion);
            _input.Move(page.Style.InteractionContext?.HoveredElement, Target(Hit(x, y).Box), Pointer(x, y));
            RelayoutIfNeeded();
            return State();
        }, ct);

    // Re-hovers after a scroll moved the page under a still pointer. Returns true when the hovered element changed.
    private bool UpdateHoverTarget(double x, double y)
    {
        var target = Target(Hit(x, y).Box);
        var page = RequirePage();
        _lastPointerHit = (x, y, page.ScrollState.OffsetVersion);
        var previous = page.Style.InteractionContext?.HoveredElement;
        if (target == previous)
        {
            return false;
        }

        _input.Hover(previous, target, Pointer(x, y));
        return true;
    }

    private void SetHoverTarget(Element? target)
    {
        var page = RequirePage();
        page.Style.InteractionContext = new SelectorMatchContext
        {
            HoveredElement = target,
        };
        _hoverStyleTarget = page.Style.HoverStyleTarget(target);
    }

    private static PointerInput Pointer(double x, double y) => new(x, y, MouseButton.Primary, EventModifiers.None);

    private static PointerInput Pointer(double x, double y, MouseButton button, bool shift, bool ctrl, bool alt, bool meta)
        => new(x, y, button, (shift ? EventModifiers.Shift : 0) | (ctrl ? EventModifiers.Control : 0)
            | (alt ? EventModifiers.Alt : 0) | (meta ? EventModifiers.Meta : 0));

    private bool TryRepaintHover(LaidOutPage page, Element? target)
    {
        if (target is null)
        {
            return true;
        }

        // A generated block can split the inline, leaving the generated content outside its children.
        if (FindBox(page.Root) is not InlineBox { IsInlineSplitPiece: false, Style: { } original, Children.Count: > 0 } box)
        {
            return false;
        }
        foreach (var child in box.Children)
        {
            if (child is not TextBox { TextNode: { } text } || text.ParentElement != target || child.Style != original)
            {
                return false;
            }
        }
        if (page.Style.ComputeHoverDecoration(target, original, _frameTimeMs) is not { } decoration)
        {
            return false;
        }

        if (ReferenceEquals(decoration, original))
        {
            _hoverPaintStyles.Remove(box);
        }
        else
        {
            _hoverPaintStyles[box] = decoration;
        }
        return true;

        Box? FindBox(Box current)
        {
            if (current.Element == target)
            {
                return current;
            }
            foreach (var child in current.Children)
            {
                if (FindBox(child) is { } found)
                {
                    return found;
                }
            }
            return null;
        }
    }

    private ComputedStyle? HoverPaintStyle(Box box)
        => _hoverPaintStyles.GetValueOrDefault(box is TextBox { Parent: { } parent } ? parent : box);

    // The style PaintFrame paints a box with: a relayout bakes animations
    // into the tree, and a hover repaint overrides it.
    private ComputedStyle? PaintStyle(Box box) => HoverPaintStyle(box) ?? box.Style;

    public Task<Result<PageState, RenderError>> ClickAsync(double x, double y, CancellationToken ct = default)
        => NavigatingAsync(() => ClickElementAsync(Target(Hit(x, y).Box), x, y), ct);

    public Task<Result<PageState, RenderError>> ClickAsync(string selector, CancellationToken ct = default)
        => NavigatingAsync(() => ClickElementAsync(First(selector), 0, 0), ct);

    /// <summary>
    /// Presses <paramref name="button"/> at a viewport point and dispatches <c>pointerdown</c> and <c>mousedown</c>,
    /// or <c>pointermove</c> and <c>mousedown</c> when another button is already held. The button stays held, so
    /// <see cref="MoveAsync"/> reports it in <c>buttons</c>, until <see cref="MouseUpAsync"/> releases it.
    /// </summary>
    public Task<PageState> MouseDownAsync(double x, double y, MouseButton button, bool shift = false, bool ctrl = false,
        bool alt = false, bool meta = false, CancellationToken ct = default)
        => StateAsync(() =>
        {
            _input.Press(Target(Hit(x, y).Box), Pointer(x, y, button, shift, ctrl, alt, meta));
            Relayout();
            return State();
        }, ct);

    /// <summary>
    /// Releases <paramref name="button"/> at a viewport point and dispatches <c>pointerup</c> and <c>mouseup</c>, or
    /// <c>pointermove</c> and <c>mouseup</c> while another button stays held. A release over the element that received
    /// the matching <c>mousedown</c> also dispatches <c>click</c> for the primary button, which can follow a link, or
    /// <c>auxclick</c> for another button.
    /// </summary>
    public Task<Result<PageState, RenderError>> MouseUpAsync(double x, double y, MouseButton button, bool shift = false,
        bool ctrl = false, bool alt = false, bool meta = false, CancellationToken ct = default)
        => NavigatingAsync(() =>
        {
            _input.Release(Target(Hit(x, y).Box), Pointer(x, y, button, shift, ctrl, alt, meta));
            Relayout();
            return Task.FromResult(Result<PageState, RenderError>.Ok(State()));
        }, ct);

    /// <summary>
    /// Types <paramref name="text"/> one character at a time, a surrogate pair counting as one. Each character is
    /// a <see cref="PressKeyAsync"/>, with Shift held where a US keyboard needs it. Empty text fires nothing.
    /// </summary>
    /// <exception cref="NoTextControlFocusedException">
    /// A character found no focused text control or editing host taking input, or the text is empty and none has focus. The key events of
    /// every character have fired by then.
    /// </exception>
    public Task<PageState> TypeTextAsync(string text, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(text);
            var document = RequirePage().Document;
            var missing = text.Length == 0 ? NoTextControl(document, document.FocusedElement) : null;
            for (var index = 0; index < text.Length;)
            {
                var length = char.IsSurrogatePair(text, index) ? 2 : 1;
                var character = text.Substring(index, length);
                index += length;
                var shift = KeyboardKeys.Physical(character).Shifted ? EventModifiers.Shift : EventModifiers.None;
                var receiver = _input.PressKey(character, shift);
                missing ??= NoTextControl(document, receiver);
            }
            // Key handlers may have changed the page, so lay out before reporting the failure.
            Relayout();
            return missing is null ? State() : throw missing;
        }, ct);

    /// <summary>
    /// Presses and releases <paramref name="key"/>, a UI Events <c>key</c> value such as <c>a</c>, <c>Enter</c> or
    /// <c>ArrowLeft</c>, with the given modifiers held. <c>keydown</c> and <c>keyup</c> target the focused element,
    /// or the body when none has focus. They carry the <c>code</c>, <c>keyCode</c> and <c>location</c> of the US
    /// keyboard key. Unless the page cancels them, the key runs the browser default actions that
    /// <see cref="HtmlKeyboard"/> lists.
    /// </summary>
    public Task<PageState> PressKeyAsync(string key, bool shift = false, bool ctrl = false,
        bool alt = false, bool meta = false, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            var modifiers = (shift ? EventModifiers.Shift : 0) | (ctrl ? EventModifiers.Control : 0)
                | (alt ? EventModifiers.Alt : 0) | (meta ? EventModifiers.Meta : 0);
            _ = _input.PressKey(key, modifiers);
            Relayout();
            return State();
        }, ct);

    private static NoTextControlFocusedException? NoTextControl(Document document, Element? focused) => focused switch
    {
        _ when Starling.Dom.Editing.EditingHost.ForInput(document) is not null => null,
        null => new NoTextControlFocusedException("No element is focused."),
        _ when HtmlFormControls.IsTextControl(focused) => null,
        _ => new NoTextControlFocusedException("The focused element is not a text control."),
    };

    private Task<Result<PageState, RenderError>> ClickElementAsync(Element? target, double x, double y)
    {
        if (target is not null)
        {
            _input.Click(target, Pointer(x, y));
            Relayout();
        }

        return Task.FromResult(Result<PageState, RenderError>.Ok(State()));
    }

    // [HTML] "update the rendering": a focused element that is no longer focusable or rendered loses focus.
    private void FixUpFocus()
    {
        var page = RequirePage();
        if (page.Document.FocusedElement is not { } focused)
        {
            return;
        }

        // Only a relayout, which replaces the page, can change whether the element has a box.
        if (_focusRendered is not { } known || !ReferenceEquals(known.Page, page) || !ReferenceEquals(known.Element, focused))
        {
            _focusRendered = known = (page, focused, HasBox(page.Root, focused));
        }

        _input.FixUpFocus(known.Rendered);

        static bool HasBox(Box box, Element element)
        {
            if (ReferenceEquals(box.Element, element))
            {
                return true;
            }

            foreach (var child in box.Children)
            {
                if (HasBox(child, element))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void Dispatch(EventTarget target, Event evt) => _input.Dispatch(target, evt);

    private BoxHitTester.HitResult Hit(double x, double y)
    {
        ValidatePoint(x, y);
        var page = RequirePage();
        var scroll = page.ScrollState.Root;
        return BoxHitTester.HitTest(page.Root, x + scroll.OffsetX, y + scroll.OffsetY,
            scroll.OffsetX, scroll.OffsetY, page.ScrollOffsetLookup, page.StickyShiftLookup, PaintStyle);
    }

    private static Element? Target(Box? box)
    {
        for (; box is not null; box = box.Parent)
        {
            if (box.Element is { } element)
            {
                return element;
            }
        }
        return null;
    }

    private static void ValidatePoint(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Coordinates must be finite.");
        }
    }
}

/// <summary>A mouse button, numbered as the DOM <c>MouseEvent.button</c> value.</summary>
public enum MouseButton
{
    Primary = 0,
    Auxiliary = 1,
    Secondary = 2,
}
