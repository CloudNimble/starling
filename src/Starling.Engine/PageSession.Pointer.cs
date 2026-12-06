// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Common;
using Starling.Css.Cascade;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Paint.Svg;

namespace Starling.Engine;

public sealed partial class PageSession
{
    // Like the default double-click settings of Windows and GNOME: a press within this many milliseconds of page
    // time and this many CSS pixels on each axis of the last press of the same button extends its click run.
    private const long MultiClickIntervalMs = 500;
    private const double MultiClickSlop = 4;

    private Element? _hoverStyleTarget;
    private readonly Dictionary<Box, ComputedStyle> _hoverPaintStyles = [];
    private (double X, double Y, int ScrollVersion)? _lastPointerHit;
    private readonly Dictionary<MouseButton, Element> _pressTargets = [];
    private ushort _heldButtons;

    // [Pointer Events] the PREVENT MOUSE EVENT flag: a cancelled pointerdown
    // suppresses mousedown, mousemove and mouseup until the last button is released.
    private bool _preventMouseEvents;

    // The viewport point the pointer last moved to, or null before the first move of a page.
    private (double X, double Y)? _pointerPosition;
    private ClickRun? _clickRun;

    // [HTML] The element being actively pointed at: the target of a primary press until its release.
    private Element? _activeElement;

    private readonly record struct ClickRun(MouseButton Button, double X, double Y, long TimeMs, int Count);

    public Task<PageState> ScrollToAsync(double x, double y, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidatePoint(x, y);
            RequirePage().ScrollState.WriteRoot(x, y);
            return State();
        }, ct);

    /// <summary>
    /// Turns the wheel at a viewport point. A cancelable <c>wheel</c> event fires at the element under the point
    /// first. Unless the page cancels it, the delta in CSS pixels scrolls the innermost scroll container under the
    /// point that can move that way on each axis, then the page. The <c>scroll</c> events fire on the next
    /// <see cref="AdvanceAsync"/>.
    /// </summary>
    public Task<PageState> ScrollAsync(double x, double y, double deltaX, double deltaY, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidatePoint(x, y);
            ValidatePoint(deltaX, deltaY);
            var pointer = NewPointer(x, y, MouseButton.Primary, EventModifiers.None);
            MovePointerIfElsewhere(pointer);
            var page = RequirePage();
            var hit = Hit(x, y).Box;
            if (OutsideInert(page.Document, InlineSvgHitTest.Target(hit, x, y, PaintStyle, page.ScrollState)) is { } target)
            {
                var wheel = new WheelEvent("wheel", BoundaryInit)
                {
                    ClientX = x,
                    ClientY = y,
                    ScreenX = x,
                    ScreenY = y,
                    Buttons = _heldButtons,
                    View = pointer.View,
                    DeltaX = deltaX,
                    DeltaY = deltaY,
                };
                Dispatch(target, wheel);
                if (wheel.DefaultPrevented)
                {
                    RelayoutIfNeeded();
                    return State();
                }
            }

            if (!ScrollController.TryScroll(page.ScrollState, hit, deltaX, deltaY, precise: true))
            {
                var root = page.ScrollState.Root;
                page.ScrollState.WriteRoot(root.OffsetX + deltaX, root.OffsetY + deltaY);
            }

            RelayoutIfNeeded();
            return State();
        }, ct);

    /// <summary>
    /// Moves the pointer to a viewport point. Boundary events (<c>over</c>, <c>out</c>, <c>enter</c>, <c>leave</c>)
    /// fire when the element under the pointer changes, then <c>pointermove</c> and <c>mousemove</c>, whose
    /// <c>movementX</c> and <c>movementY</c> hold the distance from the previous move.
    /// </summary>
    public Task<PageState> MoveAsync(double x, double y, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidatePoint(x, y);
            MovePointer(NewPointer(x, y, MouseButton.Primary, EventModifiers.None));
            RelayoutIfNeeded();
            return State();
        }, ct);

    private void MovePointer(PointerInput pointer)
    {
        var previous = _pointerPosition;
        _pointerPosition = (pointer.X, pointer.Y);
        ProcessPendingPointerCapture();
        UpdateHoverTarget(pointer.X, pointer.Y);
        var page = RequirePage();
        if ((page.Document.PointerCapture.CaptureTarget ?? page.Style.InteractionContext?.HoveredElement) is { } target)
        {
            var movement = previous is { } from ? (pointer.X - from.X, pointer.Y - from.Y) : (0d, 0d);
            DispatchPointerMove(target, pointer, button: -1, movement, mouse: true);
        }

        ExtendDrag(pointer.X, pointer.Y);
    }

    // A real pointer reaches a point before it presses there, so a press, release or wheel turn at a new point
    // first moves the pointer, with its hover changes and move events.
    private void MovePointerIfElsewhere(PointerInput pointer)
    {
        if (_pointerPosition != (pointer.X, pointer.Y))
        {
            MovePointer(pointer);
            RelayoutIfNeeded();
        }
    }

    private bool UpdateHoverTarget(double x, double y)
    {
        var target = HitTarget(x, y);
        var page = RequirePage();
        _lastPointerHit = (x, y, page.ScrollState.OffsetVersion);
        var previous = page.Style.InteractionContext?.HoveredElement;
        if (target == previous)
        {
            return false;
        }

        DispatchBoundaryEvents(previous, target, NewPointer(x, y, MouseButton.Primary, EventModifiers.None));
        page.Style.InteractionContext = InteractionContext(page.Document, target);
        _hoverStyleTarget = page.Style.HoverStyleTarget(target);
        return true;
    }

    private SelectorMatchContext InteractionContext(Document document, Element? hovered) => new()
    {
        HoveredElement = hovered,
        ActiveElement = _activeElement,
    };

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
            Dispatch(previous, input.Pointer("pointerout", -1, _heldButtons, BoundaryInit, target, detail: 0, NoMovement));
            foreach (var element in left)
            {
                Dispatch(element, input.Pointer("pointerleave", -1, _heldButtons, default, target, detail: 0, NoMovement));
            }

            Dispatch(previous, input.Mouse("mouseout", 0, _heldButtons, BoundaryInit, target, detail: 0, NoMovement));
            foreach (var element in left)
            {
                Dispatch(element, input.Mouse("mouseleave", 0, _heldButtons, default, target, detail: 0, NoMovement));
            }
        }

        if (target is not null)
        {
            Dispatch(target, input.Pointer("pointerover", -1, _heldButtons, BoundaryInit, previous, detail: 0, NoMovement));
            foreach (var element in entered)
            {
                Dispatch(element, input.Pointer("pointerenter", -1, _heldButtons, default, previous, detail: 0, NoMovement));
            }

            Dispatch(target, input.Mouse("mouseover", 0, _heldButtons, BoundaryInit, previous, detail: 0, NoMovement));
            foreach (var element in entered)
            {
                Dispatch(element, input.Mouse("mouseenter", 0, _heldButtons, default, previous, detail: 0, NoMovement));
            }
        }
    }

    // [UI Events] pointer and mouse events that bubble are cancelable and composed. enter and leave events are none
    // of these.
    private static readonly EventInit BoundaryInit = new(Bubbles: true, Cancelable: true, Composed: true);

    private static readonly (double X, double Y) NoMovement = (0, 0);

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

    // The style PaintFrame paints a box with: a relayout bakes animations
    // into the tree, and a hover repaint overrides it.
    private ComputedStyle? PaintStyle(Box box) => HoverPaintStyle(box) ?? box.Style;

    /// <summary>
    /// Clicks the primary button at a viewport point: the pointer moves there if it is elsewhere, then the button
    /// is pressed and released as <see cref="MouseDownAsync"/> and <see cref="MouseUpAsync"/> do.
    /// </summary>
    public Task<Result<PageState, RenderError>> ClickAsync(double x, double y, CancellationToken ct = default)
        => NavigatingAsync(() =>
        {
            ValidatePoint(x, y);
            return ClickAtAsync(NewPointer(x, y, MouseButton.Primary, EventModifiers.None), ct);
        }, ct);

    /// <summary>
    /// Clicks the first element that matches <paramref name="selector"/> as a user would. Its scroll containers and
    /// the page scroll it into view when it is not fully visible, and the click lands at the centre of its visible
    /// part. When another element covers that point, the click goes to that element, as in a browser, and the
    /// result is an error that names it. An element with no visible box gets no events and an error.
    /// </summary>
    /// <exception cref="InvalidOperationException">No element matches.</exception>
    public Task<Result<PageState, RenderError>> ClickAsync(string selector, CancellationToken ct = default)
        => NavigatingAsync(() => ClickElementAsync(selector, First(selector), offset: null, ct), ct);

    /// <summary>
    /// Clicks the first element that matches <paramref name="selector"/> at (<paramref name="offsetX"/>,
    /// <paramref name="offsetY"/>) CSS pixels from the top-left corner of its border box, scrolling it into view as
    /// <see cref="ClickAsync(string, CancellationToken)"/> does. The point may lie outside the element. When it
    /// lies outside the viewport after scrolling, nothing is clicked and the result is an error.
    /// </summary>
    /// <exception cref="InvalidOperationException">No element matches.</exception>
    public Task<Result<PageState, RenderError>> ClickAsync(string selector, double offsetX, double offsetY, CancellationToken ct = default)
        => NavigatingAsync(() =>
        {
            ValidatePoint(offsetX, offsetY);
            return ClickElementAsync(selector, First(selector), (offsetX, offsetY), ct);
        }, ct);

    /// <summary>
    /// Presses <paramref name="button"/> at a viewport point, moving the pointer there first when it is elsewhere.
    /// Dispatches <c>pointerdown</c> and <c>mousedown</c>, or <c>pointermove</c> and <c>mousedown</c> when another
    /// button is already held. The button stays held, so <see cref="MoveAsync"/> reports it in <c>buttons</c>, until
    /// <see cref="MouseUpAsync"/> releases it. <c>detail</c> counts the presses of a click run.
    /// </summary>
    public Task<PageState> MouseDownAsync(double x, double y, MouseButton button, bool shift = false, bool ctrl = false,
        bool alt = false, bool meta = false, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ValidatePoint(x, y);
            var pointer = NewPointer(x, y, button, Modifiers(shift, ctrl, alt, meta));
            MovePointerIfElsewhere(pointer);
            Press(PressTarget(x, y), pointer);
            RelayoutIfNeeded();
            return State();
        }, ct);

    /// <summary>
    /// Releases <paramref name="button"/> at a viewport point, moving the pointer there first when it is elsewhere.
    /// Dispatches <c>pointerup</c> and <c>mouseup</c>, or <c>pointermove</c> and <c>mouseup</c> while another button
    /// stays held. The release then fires <c>click</c> for the primary button, which can follow a link, or
    /// <c>auxclick</c> for another, at the nearest common ancestor of the pressed and released elements. The second
    /// click of a run also fires <c>dblclick</c>.
    /// </summary>
    public Task<Result<PageState, RenderError>> MouseUpAsync(double x, double y, MouseButton button, bool shift = false,
        bool ctrl = false, bool alt = false, bool meta = false, CancellationToken ct = default)
        => NavigatingAsync(() =>
        {
            ValidatePoint(x, y);
            var pointer = NewPointer(x, y, button, Modifiers(shift, ctrl, alt, meta));
            MovePointerIfElsewhere(pointer);
            return ReleaseAsync(PressTarget(x, y), pointer, ct);
        }, ct);

    private async Task<Result<PageState, RenderError>> ClickAtAsync(PointerInput pointer, CancellationToken ct)
    {
        MovePointerIfElsewhere(pointer);
        Press(PressTarget(pointer.X, pointer.Y), pointer);

        // A mousedown listener can change what is under the pointer.
        RelayoutIfNeeded();
        return await ReleaseAsync(PressTarget(pointer.X, pointer.Y), pointer, ct).ConfigureAwait(false);
    }

    // Clicks element at offset from its border box's top-left corner, or at the centre of its visible part.
    private async Task<Result<PageState, RenderError>> ClickElementAsync(string selector, Element element, (double X, double Y)? offset,
        CancellationToken ct)
    {
        if (ScrollIntoView(element, offset) is not { } point)
        {
            return Result<PageState, RenderError>.Err(new RenderError(offset is null
                ? $"The element matching '{selector}' has no visible box to click."
                : $"The point to click in the element matching '{selector}' is not in the viewport."));
        }

        var hit = HitTarget(point.X, point.Y);
        var result = await ClickAtAsync(NewPointer(point.X, point.Y, MouseButton.Primary, EventModifiers.None), ct)
            .ConfigureAwait(false);
        if (result.IsErr || (hit is not null && IsInclusiveAncestor(element, hit)))
        {
            return result;
        }

        var where = string.Create(CultureInfo.InvariantCulture, $"({point.X:0.##}, {point.Y:0.##})");
        var covering = hit is null ? "nothing" : Describe(hit);
        return Result<PageState, RenderError>.Err(new RenderError(
            $"The click at {where} for the element matching '{selector}' reached {covering}, which covers it."));

        static string Describe(Element element)
            => "<" + element.LocalName + (element.Id.Length > 0 ? "#" + element.Id : "") + ">";
    }

    // Scrolls each scroll container of the element's first box, then the page, to centre the box on an axis where
    // it is not fully visible. Returns the viewport centre of the box's visible part, or null when no part shows.
    private (double X, double Y)? ScrollIntoView(Element element, (double X, double Y)? offset)
    {
        var page = RequirePage();
        var store = page.ScrollState;
        if (Locate(page, element) is not { } placement)
        {
            return null;
        }

        foreach (var container in placement.ScrollContainers)
        {
            if (!store.TryGet(container, out var state) || Locate(page, container) is not { } port
                || Locate(page, element) is not { } current)
            {
                continue;
            }

            var portX = port.BorderBox.X + port.Border.Left;
            var portY = port.BorderBox.Y + port.Border.Top;
            var dx = CentreOffset(current.BorderBox.X, current.BorderBox.Width, portX, state.ScrollportWidth);
            var dy = CentreOffset(current.BorderBox.Y, current.BorderBox.Height, portY, state.ScrollportHeight);
            if (dx != 0 || dy != 0)
            {
                store.Write(container, state.OffsetX + dx, state.OffsetY + dy);
            }
        }

        if (Locate(page, element) is not { } inner)
        {
            return null;
        }

        placement = inner;
        if (!placement.FixedToViewport)
        {
            var root = store.Root;
            var dx = CentreOffset(placement.BorderBox.X, placement.BorderBox.Width, root.OffsetX, _options.Viewport.Width);
            var dy = CentreOffset(placement.BorderBox.Y, placement.BorderBox.Height, root.OffsetY, _options.Viewport.Height);
            if (dx != 0 || dy != 0)
            {
                store.WriteRoot(root.OffsetX + dx, root.OffsetY + dy);
                placement = Locate(page, element) ?? placement;
            }
        }

        var scroll = store.Root;
        if (offset is { } at)
        {
            var x = placement.BorderBox.X - scroll.OffsetX + at.X;
            var y = placement.BorderBox.Y - scroll.OffsetY + at.Y;
            return x >= 0 && y >= 0 && x < _options.Viewport.Width && y < _options.Viewport.Height ? (x, y) : null;
        }

        var visible = placement.Visible;
        var left = Math.Max(visible.X - scroll.OffsetX, 0);
        var top = Math.Max(visible.Y - scroll.OffsetY, 0);
        var right = Math.Min(visible.Right - scroll.OffsetX, _options.Viewport.Width);
        var bottom = Math.Min(visible.Bottom - scroll.OffsetY, _options.Viewport.Height);
        return right > left && bottom > top ? ((left + right) / 2, (top + bottom) / 2) : null;

        // The scroll that centres [start, start + size) in [portStart, portStart + port), or 0 when it already fits.
        static double CentreOffset(double start, double size, double portStart, double port)
            => start >= portStart && start + size <= portStart + port ? 0 : start + (size / 2) - (portStart + (port / 2));
    }

    private BoxHitTester.Placement? Locate(LaidOutPage page, Element element)
    {
        var scroll = page.ScrollState.Root;
        return BoxHitTester.Locate(page.Root, element, scroll.OffsetX, scroll.OffsetY, page.ScrollOffsetLookup,
            page.StickyShiftLookup, PaintStyle) ?? LocateInSvg(page, element);
    }

    // An element inside an inline svg has no box: it is placed by its
    // bounding box in the svg's content box.
    private BoxHitTester.Placement? LocateInSvg(LaidOutPage page, Element element)
    {
        if (InlineSvgScene.OutermostSvg(element) is not { } svg || ReferenceEquals(svg, element)
            || svg.OwnerDocument is not { } document || Locate(page, svg) is not { } outer)
        {
            return null;
        }

        var x = outer.BorderBox.X + outer.Border.Left + outer.Padding.Left;
        var y = outer.BorderBox.Y + outer.Border.Top + outer.Padding.Top;
        var width = outer.BorderBox.Width - outer.Border.Left - outer.Border.Right - outer.Padding.Left - outer.Padding.Right;
        var height = outer.BorderBox.Height - outer.Border.Top - outer.Border.Bottom - outer.Padding.Top - outer.Padding.Bottom;
        if (InlineSvgScene.For(document).Geometry(element, width, height) is not { } geometry)
        {
            return null;
        }

        var bounds = geometry.Bounds;
        var box = new Rect(x + bounds.X, y + bounds.Y, bounds.Width, bounds.Height);
        return new BoxHitTester.Placement(box, BoxHitTester.Intersect(box, outer.Visible), Edges.Zero, Edges.Zero, outer.ScrollContainers,
            outer.FixedToViewport);
    }

    private static bool IsInclusiveAncestor(Element ancestor, Node node)
    {
        for (Node? current = node; current is not null; current = ComposedParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static Node? ComposedParent(Node node) => node.ParentNode is ShadowRoot root ? root.Host : node.ParentNode;

    // [UI Events] A click whose press and release targets differ goes to their nearest common inclusive ancestor.
    private static Element? CommonAncestor(Element pressed, Element released)
    {
        for (Node? node = pressed; node is not null; node = ComposedParent(node))
        {
            if (node is Element candidate && IsInclusiveAncestor(candidate, released))
            {
                return candidate;
            }
        }

        return null;
    }

    private Element? PressTarget(double x, double y)
    {
        var target = HitTarget(x, y);
        return target is null || target.HasAttribute("disabled") ? null : target;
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
        var count = _clickRun is { } run && run.Button == pointer.Button && _frameTimeMs - run.TimeMs <= MultiClickIntervalMs
            && Math.Abs(pointer.X - run.X) <= MultiClickSlop && Math.Abs(pointer.Y - run.Y) <= MultiClickSlop
            ? run.Count + 1
            : 1;
        _clickRun = new ClickRun(pointer.Button, pointer.X, pointer.Y, _frameTimeMs, count);
        if ((document.PointerCapture.CaptureTarget ?? hit) is not { } target)
        {
            return;
        }

        _pressTargets[pointer.Button] = target;
        HtmlFocus.NotePointerInput(document);
        if (pointer.Button == MouseButton.Primary)
        {
            _activeElement = target;
        }

        if (first)
        {
            var down = pointer.Pointer("pointerdown", (short)pointer.Button, _heldButtons, BoundaryInit, null, detail: 0, NoMovement);
            Dispatch(target, down);
            _preventMouseEvents = down.DefaultPrevented;
            HtmlPopover.LightDismiss(document, target, pointerDown: true);
            HtmlDialog.LightDismiss(document, rawHit, pointerDown: true);
        }
        else
        {
            DispatchPointerMove(target, pointer, (short)pointer.Button, NoMovement, mouse: false);
        }

        var mouseDown = pointer.Mouse("mousedown", (short)pointer.Button, _heldButtons, BoundaryInit, null, count, NoMovement);
        if (!_preventMouseEvents)
        {
            Dispatch(target, mouseDown);
        }

        if (!mouseDown.DefaultPrevented && pointer.Button == MouseButton.Primary)
        {
            HtmlFocus.FocusFromPointer(document, target);
            SelectFromPress(target, pointer.X, pointer.Y, count, (pointer.Modifiers & EventModifiers.Shift) != 0);
        }

        // The session follows the macOS and Linux order: contextmenu after the press.
        if (pointer.Button == MouseButton.Secondary)
        {
            Dispatch(target, pointer.Pointer("contextmenu", (short)pointer.Button, _heldButtons, BoundaryInit, null, detail: 0, NoMovement));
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
        if (pointer.Button == MouseButton.Primary)
        {
            _activeElement = null;
            _drag = null;
        }

        var count = _clickRun is { } run && run.Button == pointer.Button ? run.Count : 1;
        ProcessPendingPointerCapture();
        var captured = document.PointerCapture.CaptureTarget;
        Element? clickTarget = null;
        if ((captured ?? hit) is { } target)
        {
            if (last)
            {
                Dispatch(target, pointer.Pointer("pointerup", (short)pointer.Button, 0, BoundaryInit, null, detail: 0, NoMovement));
                HtmlPopover.LightDismiss(document, target, pointerDown: false);
                HtmlDialog.LightDismiss(document, rawHit, pointerDown: false);
            }
            else
            {
                DispatchPointerMove(target, pointer, (short)pointer.Button, NoMovement, mouse: false);
            }

            if (!_preventMouseEvents)
            {
                Dispatch(target, pointer.Mouse("mouseup", (short)pointer.Button, _heldButtons, BoundaryInit, null, count, NoMovement));
            }

            clickTarget = captured ?? (pressed is { IsConnectedToDocument: true } ? CommonAncestor(pressed, target) : null);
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
            var type = pointer.Button == MouseButton.Primary ? "click" : "auxclick";
            Dispatch(clickTarget, pointer.Pointer(type, (short)pointer.Button, _heldButtons, BoundaryInit, null, count, NoMovement));

            // [UI Events] dblclick follows the second click of a primary-button run.
            if (pointer.Button == MouseButton.Primary && count == 2 && clickTarget.IsConnectedToDocument)
            {
                Dispatch(clickTarget, pointer.Mouse("dblclick", (short)pointer.Button, _heldButtons, BoundaryInit, null, count, NoMovement));
            }
        }

        RelayoutIfNeeded();
        return Result<PageState, RenderError>.Ok(State());
    }

    // A trusted pointermove carries itself as its one coalesced event.
    private void DispatchPointerMove(Element target, PointerInput pointer, short button, (double X, double Y) movement, bool mouse)
    {
        var coalesced = pointer.Pointer("pointermove", button, _heldButtons, BoundaryInit, null, detail: 0, movement);
        coalesced.IsTrusted = true;
        coalesced.Target = target;
        Dispatch(target, pointer.Pointer("pointermove", button, _heldButtons, BoundaryInit, null, detail: 0, movement, [coalesced]));
        if (mouse && !_preventMouseEvents)
        {
            Dispatch(target, pointer.Mouse("mousemove", 0, _heldButtons, BoundaryInit, null, detail: 0, movement));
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

    // Forgets the pointer state that belongs to the outgoing page.
    private void ResetPointer()
    {
        _hoverStyleTarget = null;
        _lastPointerHit = null;
        _pressTargets.Clear();
        _pointerPosition = null;
        _clickRun = null;
        _activeElement = null;
        _drag = null;
    }

    // [UI Events] buttons numbers the secondary and auxiliary bits the other way round from button.
    private static ushort ButtonMask(MouseButton button) => button switch
    {
        MouseButton.Primary => 1,
        MouseButton.Auxiliary => 4,
        MouseButton.Secondary => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Unknown mouse button."),
    };

    private static EventModifiers Modifiers(bool shift, bool ctrl, bool alt, bool meta)
        => (shift ? EventModifiers.Shift : 0) | (ctrl ? EventModifiers.Control : 0)
            | (alt ? EventModifiers.Alt : 0) | (meta ? EventModifiers.Meta : 0);

    private PointerInput NewPointer(double x, double y, MouseButton button, EventModifiers modifiers)
        => new(x, y, button, modifiers, RequirePage().Document.WindowTarget);

    // Coordinates are viewport-relative. The session has no window chrome, so screen and client coordinates match.
    private readonly record struct PointerInput(double X, double Y, MouseButton Button, EventModifiers Modifiers, EventTarget? View)
    {
        public MouseEvent Mouse(string type, short button, int buttons, EventInit init, EventTarget? related, int detail,
            (double X, double Y) movement) => new(type, init)
            {
                ClientX = X,
                ClientY = Y,
                ScreenX = X,
                ScreenY = Y,
                MovementX = movement.X,
                MovementY = movement.Y,
                Button = button,
                Buttons = (ushort)buttons,
                Modifiers = Modifiers,
                RelatedTarget = related,
                Detail = detail,
                View = View,
            };

        // [Pointer Events] the mouse is pointer 1. Without pressure hardware, pressure
        // is 0.5 while a button is held.
        public PointerEvent Pointer(string type, short button, int buttons, EventInit init, EventTarget? related, int detail,
            (double X, double Y) movement, IReadOnlyList<PointerEvent>? coalesced = null) => new(type, init)
            {
                ClientX = X,
                ClientY = Y,
                ScreenX = X,
                ScreenY = Y,
                MovementX = movement.X,
                MovementY = movement.Y,
                Button = button,
                Buttons = (ushort)buttons,
                Modifiers = Modifiers,
                RelatedTarget = related,
                Detail = detail,
                View = View,
                PointerId = PointerEvent.MousePointerId,
                PointerType = "mouse",
                IsPrimary = true,
                Pressure = buttons == 0 ? 0 : 0.5f,
                CoalescedEvents = coalesced ?? [],
            };
    }

    // HTML §6.3: inert nodes outside a modal dialog take no pointer events. The
    // dialog's backdrop covers them, and its events target the dialog.
    private static Element? OutsideInert(Document document, Element? hit) =>
        hit is not null && HtmlDialog.IsInert(hit) ? HtmlDialog.BlockingDialog(document) : hit;

    private BoxHitTester.HitResult Hit(double x, double y)
    {
        ValidatePoint(x, y);
        var page = RequirePage();
        var scroll = page.ScrollState.Root;
        return BoxHitTester.HitTest(page.Root, x + scroll.OffsetX, y + scroll.OffsetY,
            scroll.OffsetX, scroll.OffsetY, page.ScrollOffsetLookup, page.StickyShiftLookup, PaintStyle);
    }

    private Element? HitTarget(double x, double y)
        => InlineSvgHitTest.Target(Hit(x, y).Box, x, y, PaintStyle, RequirePage().ScrollState);
}

/// <summary>A mouse button, numbered as the DOM <c>MouseEvent.button</c> value.</summary>
public enum MouseButton
{
    Primary = 0,
    Auxiliary = 1,
    Secondary = 2,
}
