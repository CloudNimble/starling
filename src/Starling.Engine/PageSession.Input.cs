// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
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
    private Element? _pressTarget;
    private ushort _heldButtons;

    public Task<PageState> ScrollToAsync(double x, double y, CancellationToken ct = default)
        => ReadAsync(() =>
        {
            ValidatePoint(x, y);
            RequirePage().ScrollState.WriteRoot(x, y);
            return State();
        }, ct);

    public Task<PageState> ScrollAsync(double x, double y, double deltaX, double deltaY, CancellationToken ct = default)
        => ReadAsync(() =>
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
        => ReadAsync(() =>
        {
            Focus(First(selector));
            Relayout();
            return State();
        }, ct);

    public Task<PageState> MoveAsync(double x, double y, CancellationToken ct = default)
        => ReadAsync(() =>
        {
            UpdateHoverTarget(x, y);
            if (RequirePage().Style.InteractionContext?.HoveredElement is { } target)
            {
                Dispatch(target, new MouseEvent("mousemove", new EventInit(Bubbles: true))
                { ClientX = x, ClientY = y, Buttons = _heldButtons });
            }
            RelayoutIfNeeded();
            return State();
        }, ct);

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

        if (previous is not null)
        {
            Dispatch(previous, new MouseEvent("mouseout", new EventInit(Bubbles: true))
            { ClientX = x, ClientY = y, Buttons = _heldButtons, RelatedTarget = target });
        }
        if (target is not null)
        {
            Dispatch(target, new MouseEvent("mouseover", new EventInit(Bubbles: true))
            { ClientX = x, ClientY = y, Buttons = _heldButtons, RelatedTarget = previous });
        }

        page.Style.InteractionContext = new SelectorMatchContext
        {
            HoveredElement = target,
            FocusedElement = page.Document.FocusedElement,
        };
        _hoverStyleTarget = page.Style.HoverStyleTarget(target);
        return true;
    }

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

    public Task<Result<PageState, RenderError>> ClickAsync(double x, double y, CancellationToken ct = default)
        => RunAsync(() => ClickElementAsync(Target(Hit(x, y).Box), x, y, ct), ct);

    public Task<Result<PageState, RenderError>> ClickAsync(string selector, CancellationToken ct = default)
        => RunAsync(() => ClickElementAsync(First(selector), 0, 0, ct), ct);

    /// <summary>
    /// Presses <paramref name="button"/> at a viewport point and dispatches <c>mousedown</c>. The button stays held,
    /// so <see cref="MoveAsync"/> reports it in <c>buttons</c>, until <see cref="MouseUpAsync"/> releases it.
    /// </summary>
    public Task<PageState> MouseDownAsync(double x, double y, MouseButton button, bool shift = false, bool ctrl = false,
        bool alt = false, bool meta = false, CancellationToken ct = default)
        => ReadAsync(() =>
        {
            var pointer = new PointerInput(x, y, button, shift, ctrl, alt, meta);
            var target = Target(Hit(x, y).Box);
            var mask = ButtonMask(button);
            var pressed = target is null || target.HasAttribute("disabled") ? null : target;
            if (pressed is not null)
            {
                Press(pressed, pointer);
            }
            _heldButtons |= mask;
            if (button == MouseButton.Primary)
            {
                _pressTarget = pressed;
            }
            Relayout();
            return State();
        }, ct);

    /// <summary>
    /// Releases <paramref name="button"/> at a viewport point and dispatches <c>mouseup</c>. A primary release over
    /// the element that received the matching <c>mousedown</c> also dispatches <c>click</c>, which can follow a link.
    /// </summary>
    public Task<Result<PageState, RenderError>> MouseUpAsync(double x, double y, MouseButton button, bool shift = false,
        bool ctrl = false, bool alt = false, bool meta = false, CancellationToken ct = default)
        => RunAsync(() =>
        {
            var pointer = new PointerInput(x, y, button, shift, ctrl, alt, meta);
            var target = Target(Hit(x, y).Box);
            var pressed = _pressTarget;
            _heldButtons &= (ushort)~ButtonMask(button);
            if (button == MouseButton.Primary)
            {
                _pressTarget = null;
            }
            if (target is null || target.HasAttribute("disabled"))
            {
                Relayout();
                return Task.FromResult(Result<PageState, RenderError>.Ok(State()));
            }
            return ReleaseAsync(target, pointer, button == MouseButton.Primary && target == pressed, ct);
        }, ct);

    /// <summary>
    /// Types <paramref name="text"/> one character at a time, a surrogate pair counting as one. Each character
    /// fires <c>keydown</c> on the focused element, or the body when none has focus, then inserts into a focused
    /// text control with <c>beforeinput</c> and <c>input</c> unless <c>keydown</c> was cancelled, then fires
    /// <c>keyup</c>. A character goes to the element focused before its <c>keydown</c>. Empty text fires nothing.
    /// </summary>
    /// <exception cref="NoTextControlFocusedException">
    /// A character found no focused text control, or the text is empty and none has focus. The key events of
    /// every character have fired by then.
    /// </exception>
    public Task<PageState> TypeTextAsync(string text, CancellationToken ct = default)
        => ReadAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(text);
            var document = RequirePage().Document;
            var missing = text.Length == 0 ? NoTextControl(document.FocusedElement) : null;
            for (var index = 0; index < text.Length;)
            {
                var length = char.IsSurrogatePair(text, index) ? 2 : 1;
                var character = text.Substring(index, length);
                index += length;
                var key = new KeyInput(character, Shift: false, Ctrl: false, Alt: false, Meta: false);
                missing ??= NoTextControl(document.FocusedElement);
                var (target, cancelled) = KeyDown(document, key);
                if (!cancelled && target is Element control && HtmlFormControls.IsTextControl(control))
                {
                    EditText(control, character, "insertText");
                }
                Dispatch(target, key.Create("keyup"));
            }
            // Key handlers may have changed the page, so lay out before reporting the failure.
            Relayout();
            return missing is null ? State() : throw missing;
        }, ct);

    public Task<PageState> PressKeyAsync(string key, bool shift = false, bool ctrl = false,
        bool alt = false, bool meta = false, CancellationToken ct = default)
        => ReadAsync(() =>
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            var page = RequirePage();
            var input = new KeyInput(key, shift, ctrl, alt, meta);
            var (target, cancelled) = KeyDown(page.Document, input);
            if (!cancelled && target is Element el && HtmlFormControls.IsTextControl(el)
                && !ctrl && !alt && !meta)
            {
                if (key == "Backspace")
                {
                    EditText(el, "", "deleteContentBackward");
                }
                else if (key == "Delete")
                {
                    EditText(el, "", "deleteContentForward");
                }
                else if (key.Length == 1 || (key.Length == 2 && char.IsSurrogatePair(key, 0)))
                {
                    EditText(el, key, "insertText");
                }
                else if (key == "Enter" && el.LocalName == "textarea")
                {
                    EditText(el, "\n", "insertLineBreak");
                }
            }
            if (!cancelled && key == "Tab" && !ctrl && !alt && !meta)
            {
                MoveFocus(page.Document, backward: shift);
            }
            Dispatch(target, input.Create("keyup"));
            Relayout();
            return State();
        }, ct);

    private (EventTarget Target, bool Cancelled) KeyDown(Document document, KeyInput key)
    {
        var target = KeyTarget(document);
        var down = key.Create("keydown");
        Dispatch(target, down);
        return (target, down.DefaultPrevented);
    }

    // [UI Events] A key event targets the focused element, or the body element when nothing has focus.
    private static EventTarget KeyTarget(Document document)
        => document.FocusedElement ?? document.Body ?? (EventTarget)document;

    private static NoTextControlFocusedException? NoTextControl(Element? focused) => focused switch
    {
        null => new NoTextControlFocusedException("No element is focused."),
        _ when HtmlFormControls.IsTextControl(focused) => null,
        _ => new NoTextControlFocusedException("The focused element is not a text control."),
    };

    private readonly record struct KeyInput(string Key, bool Shift, bool Ctrl, bool Alt, bool Meta)
    {
        public KeyboardEvent Create(string type) => new(type, new EventInit(Bubbles: true, Cancelable: true))
        {
            Key = Key,
            ShiftKey = Shift,
            CtrlKey = Ctrl,
            AltKey = Alt,
            MetaKey = Meta,
        };
    }

    private async Task<Result<PageState, RenderError>> ClickElementAsync(Element? target, double x, double y, CancellationToken ct)
    {
        if (target is null || target.HasAttribute("disabled"))
        {
            return Result<PageState, RenderError>.Ok(State());
        }
        var pointer = new PointerInput(x, y, MouseButton.Primary, false, false, false, false);
        Press(target, pointer);
        return await ReleaseAsync(target, pointer, click: true, ct).ConfigureAwait(false);
    }

    private void Press(Element target, PointerInput pointer)
    {
        var down = pointer.Create("mousedown", _heldButtons | ButtonMask(pointer.Button));
        Dispatch(target, down);
        if (!down.DefaultPrevented && pointer.Button == MouseButton.Primary
            && (HtmlFormControls.IsFormControl(target) || target.HasAttribute("tabindex")))
        {
            Focus(target);
        }
    }

    private async Task<Result<PageState, RenderError>> ReleaseAsync(Element target, PointerInput pointer, bool click,
        CancellationToken ct)
    {
        Dispatch(target, pointer.Create("mouseup", _heldButtons));
        if (click)
        {
            FollowLinksAcrossDocuments(RequirePage().Document);
            _pendingNavigation = null;
            Dispatch(target, pointer.Create("click", _heldButtons));
            if (_pendingNavigation is { } url)
            {
                _pendingNavigation = null;
                return await NavigateToAsync(url, ct).ConfigureAwait(false);
            }
        }
        Relayout();
        return Result<PageState, RenderError>.Ok(State());
    }

    // Click activation follows links during dispatch. The script session's handler covers same-document fragment
    // links; this one records any other link so the click can load it once dispatch returns.
    private void FollowLinksAcrossDocuments(Document document)
    {
        if (ReferenceEquals(_linkDocument, document))
        {
            return;
        }

        _linkDocument = document;
        var scripted = HtmlActivation.GetHyperlinkHandler(document);
        HtmlActivation.SetHyperlinkHandler(document, (anchor, href) =>
        {
            if (scripted?.Invoke(anchor, href) == true)
            {
                return true;
            }

            if (LinkResolver.Resolve(href, _history.Reload()) is not { } url)
            {
                return false;
            }

            _pendingNavigation = url;
            return true;
        });
    }

    // [UI Events] buttons numbers the secondary and auxiliary bits the other way round from button.
    private static ushort ButtonMask(MouseButton button) => button switch
    {
        MouseButton.Primary => 1,
        MouseButton.Auxiliary => 4,
        MouseButton.Secondary => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Unknown mouse button."),
    };

    private readonly record struct PointerInput(double X, double Y, MouseButton Button, bool Shift, bool Ctrl, bool Alt,
        bool Meta)
    {
        public MouseEvent Create(string type, int buttons) => new(type, new EventInit(Bubbles: true, Cancelable: true))
        {
            ClientX = X,
            ClientY = Y,
            Button = (short)Button,
            Buttons = (ushort)buttons,
            ShiftKey = Shift,
            CtrlKey = Ctrl,
            AltKey = Alt,
            MetaKey = Meta,
        };
    }

    // [HTML] Sequential focus navigation: positive tabindex values first in ascending order, then tabindex 0 and
    // focusable-by-default elements in tree order. The ends wrap because the session has no browser chrome.
    private void MoveFocus(Document document, bool backward)
    {
        var order = document.DescendantElements()
            .Select(el => (Element: el, Index: TabIndex(el)))
            .Where(entry => entry.Index >= 0)
            .OrderBy(entry => entry.Index == 0 ? int.MaxValue : entry.Index)
            .Select(entry => entry.Element)
            .ToList();
        if (order.Count == 0)
        {
            return;
        }
        var current = document.FocusedElement is { } focused ? order.IndexOf(focused) : -1;
        var next = current < 0
            ? (backward ? order.Count - 1 : 0)
            : (current + (backward ? order.Count - 1 : 1)) % order.Count;
        Focus(order[next]);
    }

    // Returns -1 for an element that is not in the sequential focus order.
    private static int TabIndex(Element element)
    {
        if (element.HasAttribute("disabled")
            || (element.LocalName == "input" && HtmlFormControls.InputType(element).Equals("hidden", StringComparison.OrdinalIgnoreCase)))
        {
            return -1;
        }
        if (element.GetAttribute("tabindex") is { } attribute
            && int.TryParse(attribute, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out var index))
        {
            return index < 0 ? -1 : index;
        }
        var focusable = element.LocalName switch
        {
            "a" => element.HasAttribute("href"),
            "button" or "input" or "select" or "textarea" => true,
            _ => false,
        };
        return focusable ? 0 : -1;
    }

    private void Focus(Element target)
    {
        var doc = RequirePage().Document;
        if (target.HasAttribute("disabled") || doc.FocusedElement == target)
        {
            return;
        }
        var old = doc.FocusedElement;
        doc.FocusedElement = target;
        if (old is not null)
        {
            Dispatch(old, new FocusEvent("blur") { RelatedTarget = target });
            Dispatch(old, new FocusEvent("focusout", new EventInit(Bubbles: true)) { RelatedTarget = target });
        }
        if (HtmlFormControls.IsTextControl(target))
        {
            var end = HtmlFormControls.Value(target).Length;
            HtmlFormControls.SetSelectionRange(target, end, end, "none");
        }
        Dispatch(target, new FocusEvent("focus") { RelatedTarget = old });
        Dispatch(target, new FocusEvent("focusin", new EventInit(Bubbles: true)) { RelatedTarget = old });
    }

    private void EditText(Element target, string text, string inputType)
    {
        if (target.HasAttribute("readonly") || target.HasAttribute("disabled"))
        {
            return;
        }
        var before = new InputEvent("beforeinput", new EventInit(Bubbles: true, Cancelable: true))
        { Data = text.Length == 0 ? null : text, InputType = inputType };
        Dispatch(target, before);
        if (before.DefaultPrevented)
        {
            return;
        }
        var value = HtmlFormControls.Value(target);
        var start = Math.Clamp(target.SelectionStart, 0, value.Length);
        var end = Math.Clamp(target.SelectionEnd, start, value.Length);
        if (start == end && inputType == "deleteContentBackward" && start > 0)
        {
            start--;
            if (start > 0 && char.IsLowSurrogate(value[start]) && char.IsHighSurrogate(value[start - 1]))
            {
                start--;
            }
        }
        else if (start == end && inputType == "deleteContentForward" && end < value.Length)
        {
            end++;
            if (end < value.Length && char.IsHighSurrogate(value[end - 1]) && char.IsLowSurrogate(value[end]))
            {
                end++;
            }
        }
        HtmlFormControls.SetValueFromUser(target, string.Concat(value.AsSpan(0, start), text, value.AsSpan(end)));
        HtmlFormControls.SetSelectionRange(target, start + text.Length, start + text.Length, "none");
        Dispatch(target, new InputEvent("input", new EventInit(Bubbles: true)) { Data = before.Data, InputType = inputType });
    }

    private void Dispatch(EventTarget target, Event evt)
    {
        if (RequirePage().Scripting is { } scripting)
        {
            scripting.DispatchEvent(target, evt);
        }
        else
        {
            target.DispatchEvent(evt);
        }
    }

    private BoxHitTester.HitResult Hit(double x, double y)
    {
        ValidatePoint(x, y);
        var page = RequirePage();
        var scroll = page.ScrollState.Root;
        return BoxHitTester.HitTest(page.Root, x + scroll.OffsetX, y + scroll.OffsetY,
            scroll.OffsetX, scroll.OffsetY, page.ScrollOffsetLookup, page.StickyShiftLookup);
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
