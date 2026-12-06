// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Dom.Events;

namespace Starling.Engine;

/// <summary>
/// The mouse and keyboard of one page. Every event these fire is trusted, and it and every event its default
/// actions fire go through the page's script session, which grants user activation and runs the microtask
/// checkpoint after each listener. The mouse is pointer 1 of type <c>mouse</c>.
/// </summary>
public sealed class PageInput
{
    private static readonly EventInit BoundaryInit = new(Bubbles: true, Cancelable: true, Composed: true);

    private readonly Func<LaidOutPage> _page;
    private readonly Func<double, double, Element?> _hitTest;
    private readonly Func<LaidOutPage> _laidOut;
    private readonly Action<Element?> _hoverChanged;
    private readonly Func<Element, double> _controlScrollX;
    private readonly Dictionary<MouseButton, Element> _pressTargets = [];
    private ushort _heldButtons;

    // [Pointer Events] the PREVENT MOUSE EVENT flag: a cancelled pointerdown
    // suppresses mousedown, mousemove and mouseup until the last button is released.
    private bool _preventMouseEvents;

    /// <summary>Creates the input of the page that <paramref name="page"/> returns.</summary>
    /// <param name="page">The page as it is laid out now.</param>
    /// <param name="hitTest">The element under a viewport point, or null.</param>
    /// <param name="laidOut">The page laid out to match its document now, for caret geometry.</param>
    /// <param name="hoverChanged">Called with the element the pointer entered, after its boundary events and
    /// before the move that entered it.</param>
    /// <param name="controlScrollX">How far the last frame scrolled a text control's value to the left, in CSS
    /// pixels.</param>
    public PageInput(Func<LaidOutPage> page, Func<double, double, Element?> hitTest, Func<LaidOutPage> laidOut,
        Action<Element?> hoverChanged, Func<Element, double> controlScrollX)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(hitTest);
        ArgumentNullException.ThrowIfNull(laidOut);
        ArgumentNullException.ThrowIfNull(hoverChanged);
        ArgumentNullException.ThrowIfNull(controlScrollX);
        _page = page;
        _hitTest = hitTest;
        _laidOut = laidOut;
        _hoverChanged = hoverChanged;
        _controlScrollX = controlScrollX;
    }

    /// <summary>Dispatches <paramref name="evt"/> as trusted user input through the page's script session, or
    /// straight to the target on a page without scripting.</summary>
    public void Dispatch(EventTarget target, Event evt)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(evt);
        evt.IsTrusted = true;
        if (_page().Scripting is { } scripting)
        {
            scripting.DispatchEvent(target, evt);
        }
        else
        {
            target.DispatchEvent(evt);
        }
    }

    /// <summary>Forgets the buttons' press targets, for a new document.</summary>
    public void Reset() => _pressTargets.Clear();

    /// <summary>Moves focus to <paramref name="target"/> as the user's keyboard or pointer would.</summary>
    public void Focus(Element target, FocusTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(target);
        HtmlFocus.FocusFromUser(target, trigger, Dispatch);
    }

    /// <summary>The focus fixup of "update the rendering". <paramref name="focusedElementIsRendered"/> is whether
    /// the layout has a box for the focused element.</summary>
    public void FixUpFocus(bool focusedElementIsRendered)
        => HtmlFocus.FixUp(_page().Document, focusedElementIsRendered, Dispatch);

    /// <summary>A trusted click that no pointing device caused, as keyboard activation fires. Returns it, or null
    /// when a disabled control left it unfired.</summary>
    public PointerEvent? Activate(Element target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return HtmlActivation.ClickFromUser(target, Dispatch);
    }

    /// <summary>Moves the pointer from over <paramref name="previous"/> to over <paramref name="hit"/>: pending
    /// pointer capture is processed, the boundary events fire when the element changed, then <c>pointermove</c>
    /// and <c>mousemove</c> fire at the capture target or <paramref name="hit"/>.</summary>
    public void Move(Element? previous, Element? hit, PointerInput pointer)
    {
        ProcessPendingPointerCapture();
        if (!ReferenceEquals(previous, hit))
        {
            Hover(previous, hit, pointer);
        }

        if ((_page().Document.PointerCapture.CaptureTarget ?? hit) is { } target)
        {
            DispatchPointerMove(target, pointer, button: -1);
        }
    }

    /// <summary>The boundary events of the pointer leaving <paramref name="previous"/> and entering
    /// <paramref name="target"/>, as when the page scrolls under a still pointer.</summary>
    // [Pointer Events] boundary events: each pointer event comes before the matching compatibility mouse event.
    // enter and leave go to every element the pointer entered or left, outermost first for enter.
    public void Hover(Element? previous, Element? target, PointerInput pointer)
    {
        var left = previous is null ? [] : ExclusiveAncestors(previous, target);
        var entered = target is null ? [] : ExclusiveAncestors(target, previous);
        entered.Reverse();
        if (previous is not null)
        {
            Dispatch(previous, pointer.Pointer("pointerout", -1, _heldButtons, BoundaryInit, target));
            foreach (var element in left)
            {
                Dispatch(element, pointer.Pointer("pointerleave", -1, _heldButtons, default, target));
            }

            Dispatch(previous, pointer.Mouse("mouseout", 0, _heldButtons, BoundaryInit, target));
            foreach (var element in left)
            {
                Dispatch(element, pointer.Mouse("mouseleave", 0, _heldButtons, default, target));
            }
        }

        if (target is not null)
        {
            Dispatch(target, pointer.Pointer("pointerover", -1, _heldButtons, BoundaryInit, previous));
            foreach (var element in entered)
            {
                Dispatch(element, pointer.Pointer("pointerenter", -1, _heldButtons, default, previous));
            }

            Dispatch(target, pointer.Mouse("mouseover", 0, _heldButtons, BoundaryInit, previous));
            foreach (var element in entered)
            {
                Dispatch(element, pointer.Mouse("mouseenter", 0, _heldButtons, default, previous));
            }
        }

        _hoverChanged(target);
    }

    /// <summary>Presses and releases the primary button over <paramref name="target"/>. Returns the
    /// <c>click</c>, or null when none fired. A disabled target gets no events.</summary>
    public PointerEvent? Click(Element target, PointerInput pointer)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.HasAttribute("disabled"))
        {
            return null;
        }

        var primary = pointer with { Button = MouseButton.Primary };
        Press(target, primary);
        return Release(target, primary);
    }

    /// <summary>Presses a button over <paramref name="hit"/>: <c>pointerdown</c> and <c>mousedown</c>, or
    /// <c>pointermove</c> and <c>mousedown</c> when another button is already held. An uncancelled primary press
    /// moves focus and places the caret in an editing host, and a secondary press fires <c>contextmenu</c>.</summary>
    public void Press(Element? hit, PointerInput pointer)
    {
        var document = _page().Document;
        hit = Enabled(hit);
        var rawHit = hit;
        hit = OutsideInert(document, hit);
        var first = _heldButtons == 0;
        _heldButtons |= ButtonMask(pointer.Button);
        document.PointerCapture.SetButtonsActive(true);
        ProcessPendingPointerCapture();
        if ((document.PointerCapture.CaptureTarget ?? hit) is not { } target)
        {
            return;
        }

        _pressTargets[pointer.Button] = target;
        HtmlFocus.NotePointerInput(document);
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
            HtmlFocus.FocusFromPointer(document, target, Dispatch);
            PlaceCaretFromPointer(document, target, pointer.X, pointer.Y);
        }

        // The macOS and Linux order: contextmenu after the press.
        if (pointer.Button == MouseButton.Secondary)
        {
            Dispatch(target, pointer.Pointer("contextmenu", (short)pointer.Button, _heldButtons, BoundaryInit, null));
        }
    }

    /// <summary>Releases a button over <paramref name="hit"/>: <c>pointerup</c> and <c>mouseup</c>, or
    /// <c>pointermove</c> and <c>mouseup</c> while another button stays held. A release over the element that
    /// received the press fires <c>click</c> for the primary button or <c>auxclick</c> for another, and returns
    /// it; otherwise returns null.</summary>
    public PointerEvent? Release(Element? hit, PointerInput pointer)
    {
        var document = _page().Document;
        hit = Enabled(hit);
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

        if (clickTarget is null)
        {
            return null;
        }

        var click = pointer.Pointer(pointer.Button == MouseButton.Primary ? "click" : "auxclick", (short)pointer.Button,
            _heldButtons, BoundaryInit, null);
        Dispatch(clickTarget, click);
        return click;
    }

    /// <summary>Presses and releases <paramref name="key"/>, a UI Events <c>key</c> value, and runs the default
    /// actions <see cref="HtmlKeyboard"/> lists. <c>keydown</c> and <c>keyup</c> each target the element focused
    /// when it fires, since listeners and defaults can move focus. Returns the element focused after
    /// <c>keydown</c>'s listeners, which receives a typed character.</summary>
    public Element? PressKey(string key, EventModifiers modifiers)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var document = _page().Document;
        var down = KeyboardKeys.Create("keydown", key, modifiers, document.WindowTarget);
        var downTarget = HtmlKeyboard.KeyTarget(document);
        Dispatch(downTarget, down);
        var receiver = document.FocusedElement;
        HtmlKeyboard.KeyDown(document, downTarget, down, CaretLayout, Dispatch);
        var up = KeyboardKeys.Create("keyup", key, modifiers, document.WindowTarget);
        var upTarget = HtmlKeyboard.KeyTarget(document);
        Dispatch(upTarget, up);
        HtmlKeyboard.KeyUp(document, upTarget, up, Dispatch);
        return receiver;
    }

    private CaretGeometry CaretLayout() => new(_laidOut().Root);

    private static Element? Enabled(Element? hit) => hit is not null && hit.HasAttribute("disabled") ? null : hit;

    // HTML §6.3: inert nodes outside a modal dialog take no pointer events. The
    // dialog's backdrop covers them, and its events target the dialog.
    private static Element? OutsideInert(Document document, Element? hit) =>
        hit is not null && HtmlDialog.IsInert(hit) ? HtmlDialog.BlockingDialog(document) : hit;

    // A primary press in editable content focuses its editing host. When the pointer is over the host, the caret
    // goes to the text position under it; a press aimed at an element has no such point and keeps the caret that
    // focus placed.
    private void PlaceCaretFromPointer(Document document, Element target, double x, double y)
    {
        if (HtmlFormControls.IsTextControl(target))
        {
            PlaceControlCaretFromPointer(document, target, x);
            return;
        }

        if (EditingHost.Of(target) is not { } host)
        {
            return;
        }

        if (host.ParentNode is not Document && (document.FocusedElement is not { } focused || !host.Contains(focused)))
        {
            HtmlFocus.FocusFromUser(host, FocusTrigger.Pointer, Dispatch);
        }

        if (_hitTest(x, y) is not { } under || !ReferenceEquals(EditingHost.Of(under), host))
        {
            return;
        }

        var scroll = _page().ScrollState.Root;
        if (CaretLayout().GetPositionFromPoint(host, x + scroll.OffsetX, y + scroll.OffsetY) is { } position)
        {
            document.Editor.CollapseTo(host, position);
        }
    }

    // A press in a focused text control collapses its selection at the character boundary nearest
    // the pointer, measured on the value as the last frame scrolled it.
    private void PlaceControlCaretFromPointer(Document document, Element control, double x)
    {
        if (!ReferenceEquals(document.FocusedElement, control))
        {
            return;
        }

        var page = _laidOut();
        var scroll = page.ScrollState.Root;
        if (CaretGeometry.FindControl(page.Root, control) is not { } found
            || found.PlacedValue(_controlScrollX(control)) is not { } value)
        {
            return;
        }

        var caret = SelectionModel.CaretFromPoint([value], x + scroll.OffsetX, value.Y + value.Height / 2);
        if (caret.IsValid)
        {
            HtmlFormControls.SetSelectionRange(control, caret.CharOffset, caret.CharOffset, "none");
        }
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
        var document = _page().Document;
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

    // [UI Events] buttons numbers the secondary and auxiliary bits the other way round from button.
    private static ushort ButtonMask(MouseButton button) => button switch
    {
        MouseButton.Primary => 1,
        MouseButton.Auxiliary => 4,
        MouseButton.Secondary => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Unknown mouse button."),
    };
}

/// <summary>A mouse position in viewport coordinates, the button it concerns and the modifier keys held.</summary>
public readonly record struct PointerInput(double X, double Y, MouseButton Button, EventModifiers Modifiers)
{
    internal MouseEvent Mouse(string type, short button, int buttons, EventInit init, EventTarget? related) => new(type, init)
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
    internal PointerEvent Pointer(string type, short button, int buttons, EventInit init, EventTarget? related,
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
