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
    private readonly Dictionary<MouseButton, Element> _pressTargets = [];
    private ushort _heldButtons;

    // [Pointer Events] the PREVENT MOUSE EVENT flag: a cancelled pointerdown
    // suppresses mousedown, mousemove and mouseup until the last button is released.
    private bool _preventMouseEvents;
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
            Focus(First(selector));
            Relayout();
            return State();
        }, ct);

    public Task<PageState> MoveAsync(double x, double y, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ProcessPendingPointerCapture();
            UpdateHoverTarget(x, y);
            var page = RequirePage();
            if ((page.Document.PointerCapture.CaptureTarget ?? page.Style.InteractionContext?.HoveredElement) is { } target)
            {
                var input = new PointerInput(x, y, MouseButton.Primary, false, false, false, false);
                DispatchPointerMove(target, input, button: -1);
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

        DispatchBoundaryEvents(previous, target, new PointerInput(x, y, MouseButton.Primary, false, false, false, false));
        page.Style.InteractionContext = new SelectorMatchContext
        {
            HoveredElement = target,
            FocusedElement = page.Document.FocusedElement,
        };
        _hoverStyleTarget = page.Style.HoverStyleTarget(target);
        return true;
    }

    // [Pointer Events] boundary events: each pointer event comes before the
    // matching compatibility mouse event. enter and leave go to every element
    // the pointer entered or left, outermost first for enter.
    private void DispatchBoundaryEvents(Element? previous, Element? target, PointerInput input)
    {
        var left = previous is null ? [] : ExclusiveAncestors(previous, target);
        var entered = target is null ? [] : ExclusiveAncestors(target, previous);
        entered.Reverse();
        if (previous is not null)
        {
            Dispatch(previous, input.Pointer("pointerout", -1, _heldButtons, BoundaryInit, target));
            foreach (var element in left)
            {
                Dispatch(element, input.Pointer("pointerleave", -1, _heldButtons, default, target));
            }

            Dispatch(previous, input.Mouse("mouseout", 0, _heldButtons, BoundaryInit, target));
            foreach (var element in left)
            {
                Dispatch(element, input.Mouse("mouseleave", 0, _heldButtons, default, target));
            }
        }

        if (target is not null)
        {
            Dispatch(target, input.Pointer("pointerover", -1, _heldButtons, BoundaryInit, previous));
            foreach (var element in entered)
            {
                Dispatch(element, input.Pointer("pointerenter", -1, _heldButtons, default, previous));
            }

            Dispatch(target, input.Mouse("mouseover", 0, _heldButtons, BoundaryInit, previous));
            foreach (var element in entered)
            {
                Dispatch(element, input.Mouse("mouseenter", 0, _heldButtons, default, previous));
            }
        }
    }

    private static readonly EventInit BoundaryInit = new(Bubbles: true, Cancelable: true, Composed: true);

    // The element and its ancestors up to, not including, the first one that contains other.
    private static List<Element> ExclusiveAncestors(Element element, Element? other)
    {
        var list = new List<Element>();
        for (Node? node = element; node is Element current; node = node.ParentNode)
        {
            if (other is not null && current.Contains(other))
            {
                break;
            }

            list.Add(current);
        }

        return list;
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
        => NavigatingAsync(() => ClickElementAsync(Target(Hit(x, y).Box), x, y, ct), ct);

    public Task<Result<PageState, RenderError>> ClickAsync(string selector, CancellationToken ct = default)
        => NavigatingAsync(() => ClickElementAsync(First(selector), 0, 0, ct), ct);

    /// <summary>
    /// Presses <paramref name="button"/> at a viewport point and dispatches <c>pointerdown</c> and <c>mousedown</c>,
    /// or <c>pointermove</c> and <c>mousedown</c> when another button is already held. The button stays held, so
    /// <see cref="MoveAsync"/> reports it in <c>buttons</c>, until <see cref="MouseUpAsync"/> releases it.
    /// </summary>
    public Task<PageState> MouseDownAsync(double x, double y, MouseButton button, bool shift = false, bool ctrl = false,
        bool alt = false, bool meta = false, CancellationToken ct = default)
        => StateAsync(() =>
        {
            var pointer = new PointerInput(x, y, button, shift, ctrl, alt, meta);
            var target = Target(Hit(x, y).Box);
            Press(target is null || target.HasAttribute("disabled") ? null : target, pointer);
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
            var pointer = new PointerInput(x, y, button, shift, ctrl, alt, meta);
            var target = Target(Hit(x, y).Box);
            return ReleaseAsync(target is null || target.HasAttribute("disabled") ? null : target, pointer, ct);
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
        => StateAsync(() =>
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
        => StateAsync(() =>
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
            else if (!cancelled && alt && shift && !ctrl && !meta)
            {
                HtmlAccessKeys.Trigger(page.Document, key);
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
        if (key.Key == "Escape" && !down.DefaultPrevented)
        {
            _ = HtmlPopover.CloseRequest(document) || HtmlDialog.CloseRequest(document);
        }

        return (target, down.DefaultPrevented);
    }

    // HTML §6.3: inert nodes outside a modal dialog take no pointer events. The
    // dialog's backdrop covers them, and its events target the dialog.
    private static Element? OutsideInert(Document document, Element? hit) =>
        hit is not null && HtmlDialog.IsInert(hit) ? HtmlDialog.BlockingDialog(document) : hit;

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
        return await ReleaseAsync(target, pointer, ct).ConfigureAwait(false);
    }

    private void Press(Element? hit, PointerInput pointer)
    {
        var document = RequirePage().Document;
        var rawHit = hit;
        hit = OutsideInert(document, hit);
        var mask = ButtonMask(pointer.Button);
        var first = _heldButtons == 0;
        _heldButtons |= mask;
        document.PointerCapture.SetButtonsActive(true);
        ProcessPendingPointerCapture();
        if ((document.PointerCapture.CaptureTarget ?? hit) is not { } target)
        {
            return;
        }

        _pressTargets[pointer.Button] = target;
        if (first)
        {
            var down = pointer.Pointer("pointerdown", (short)pointer.Button, _heldButtons, BoundaryInit, null);
            Dispatch(target, down);
            _preventMouseEvents = down.DefaultPrevented;
            HtmlPopover.LightDismiss(document, target, pointerDown: true);
            HtmlDialog.LightDismiss(document, rawHit, pointerDown: true);
        }
        else
        {
            DispatchPointerMove(target, pointer, (short)pointer.Button, mouse: false);
        }

        var mouseDown = pointer.Mouse("mousedown", (short)pointer.Button, _heldButtons, BoundaryInit, null);
        if (!_preventMouseEvents)
        {
            Dispatch(target, mouseDown);
        }

        if (!mouseDown.DefaultPrevented && pointer.Button == MouseButton.Primary)
        {
            FocusFromPointer(document, target);
        }

        // The session follows the macOS and Linux order: contextmenu after the press.
        if (pointer.Button == MouseButton.Secondary)
        {
            Dispatch(target, pointer.Pointer("contextmenu", (short)pointer.Button, _heldButtons, BoundaryInit, null));
        }
    }

    private async Task<Result<PageState, RenderError>> ReleaseAsync(Element? hit, PointerInput pointer, CancellationToken ct)
    {
        var document = RequirePage().Document;
        var rawHit = hit;
        hit = OutsideInert(document, hit);
        _heldButtons &= (ushort)~ButtonMask(pointer.Button);
        var last = _heldButtons == 0;
        _pressTargets.Remove(pointer.Button, out var pressed);
        ProcessPendingPointerCapture();
        var captured = document.PointerCapture.CaptureTarget;
        Element? clickTarget = null;
        if ((captured ?? hit) is { } target)
        {
            if (last)
            {
                Dispatch(target, pointer.Pointer("pointerup", (short)pointer.Button, 0, BoundaryInit, null));
                HtmlPopover.LightDismiss(document, target, pointerDown: false);
                HtmlDialog.LightDismiss(document, rawHit, pointerDown: false);
            }
            else
            {
                DispatchPointerMove(target, pointer, (short)pointer.Button, mouse: false);
            }

            if (!_preventMouseEvents)
            {
                Dispatch(target, pointer.Mouse("mouseup", (short)pointer.Button, _heldButtons, BoundaryInit, null));
            }

            clickTarget = captured ?? (target == pressed ? target : null);
        }

        if (last)
        {
            // [Pointer Events] implicit release of pointer capture after pointerup.
            document.PointerCapture.SetButtonsActive(false);
            document.PointerCapture.ReleaseImplicitly();
            ProcessPendingPointerCapture();
            _preventMouseEvents = false;
        }

        if (clickTarget is not null)
        {
            if (pointer.Button != MouseButton.Primary)
            {
                Dispatch(clickTarget, pointer.Pointer("auxclick", (short)pointer.Button, _heldButtons, BoundaryInit, null));
            }
            else
            {
                Dispatch(clickTarget, pointer.Pointer("click", (short)pointer.Button, _heldButtons, BoundaryInit, null));
            }
        }
        Relayout();
        return Result<PageState, RenderError>.Ok(State());
    }

    // A trusted pointermove carries itself as its one coalesced event.
    private void DispatchPointerMove(Element target, PointerInput pointer, short button, bool mouse = true)
    {
        var coalesced = pointer.Pointer("pointermove", button, _heldButtons, BoundaryInit, null);
        coalesced.IsTrusted = true;
        coalesced.Target = target;
        Dispatch(target, pointer.Pointer("pointermove", button, _heldButtons, BoundaryInit, null, [coalesced]));
        if (mouse && !_preventMouseEvents)
        {
            Dispatch(target, pointer.Mouse("mousemove", 0, _heldButtons, BoundaryInit, null));
        }
    }

    // [Pointer Events] "process pending pointer capture" for the mouse.
    private void ProcessPendingPointerCapture()
    {
        var document = RequirePage().Document;
        foreach (var (target, type) in document.PointerCapture.ProcessPending(document))
        {
            Dispatch(target, new PointerEvent(type, new EventInit(Bubbles: true, Composed: true))
            {
                PointerId = PointerEvent.MousePointerId,
                PointerType = "mouse",
                IsPrimary = true,
                Buttons = _heldButtons,
                View = document.WindowTarget,
            });
        }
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
        private EventModifiers Modifiers =>
            (Shift ? EventModifiers.Shift : 0) | (Ctrl ? EventModifiers.Control : 0)
            | (Alt ? EventModifiers.Alt : 0) | (Meta ? EventModifiers.Meta : 0);

        public MouseEvent Mouse(string type, short button, int buttons, EventInit init, EventTarget? related) => new(type, init)
        {
            ClientX = X,
            ClientY = Y,
            Button = button,
            Buttons = (ushort)buttons,
            Modifiers = Modifiers,
            RelatedTarget = related,
        };

        // [Pointer Events] the mouse is pointer 1. Without pressure hardware, pressure
        // is 0.5 while a button is held.
        public PointerEvent Pointer(string type, short button, int buttons, EventInit init, EventTarget? related,
            IReadOnlyList<PointerEvent>? coalesced = null) => new(type, init)
            {
                ClientX = X,
                ClientY = Y,
                Button = button,
                Buttons = (ushort)buttons,
                Modifiers = Modifiers,
                RelatedTarget = related,
                PointerId = PointerEvent.MousePointerId,
                PointerType = "mouse",
                IsPrimary = true,
                Pressure = buttons == 0 ? 0 : 0.5f,
                CoalescedEvents = coalesced ?? [],
            };
    }

    // [HTML] Sequential focus navigation: positive tabindex values first in ascending order, then tabindex 0 and
    // focusable-by-default elements in tree order. The ends wrap because the session has no browser chrome.
    private void MoveFocus(Document document, bool backward)
    {
        var order = document.DescendantElements()
            .Select(el => (Element: el, Index: TabIndex(el)))
            .Where(entry => entry.Index >= 0 && !HtmlDialog.IsInert(entry.Element))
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
        var document = RequirePage().Document;
        var old = document.FocusedElement;
        if (HtmlFocus.Focus(target) && !ReferenceEquals(old, target))
        {
            PlaceCaretAtEnd(target);
        }
    }

    // A press focuses the nearest focusable ancestor of the hit element, or the viewport.
    private void FocusFromPointer(Document document, Element? hit)
    {
        var old = document.FocusedElement;
        HtmlFocus.FocusFromPointer(document, hit);
        if (document.FocusedElement is { } focused && !ReferenceEquals(old, focused))
        {
            PlaceCaretAtEnd(focused);
        }
    }

    private static void PlaceCaretAtEnd(Element target)
    {
        if (HtmlFormControls.IsTextControl(target))
        {
            var end = HtmlFormControls.Value(target).Length;
            HtmlFormControls.SetSelectionRange(target, end, end, "none");
        }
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

        HtmlFocus.FixUp(page.Document, known.Rendered);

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
        evt.IsTrusted = true;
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
