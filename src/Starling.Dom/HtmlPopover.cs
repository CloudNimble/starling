// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>The popover attribute's states. "hint" is not supported, so it is
/// an invalid value and maps to <see cref="Manual"/>.</summary>
public enum PopoverState
{
    None = 0,
    Auto,
    Manual,
}

/// <summary>HTML §6.12 the popover attribute: showing and hiding popovers,
/// the document's auto popover stack, toggle events, popover target
/// buttons and light dismiss. The engine has no top layer, so an open popover
/// paints in tree order.</summary>
public static class HtmlPopover
{
    private static readonly ConditionalWeakTable<Element, PopoverData> Popovers = [];
    private static readonly ConditionalWeakTable<Document, DocumentPopovers> Documents = [];

    /// <summary>Sets how <paramref name="document"/> queues an element task.
    /// Toggle events wait for one, and are not fired without it.</summary>
    public static void SetTaskQueue(Document document, Action<Action> queueTask)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(queueTask);
        Documents.GetOrCreateValue(document).QueueTask = queueTask;
    }

    /// <summary>The state of the element's popover attribute.</summary>
    public static PopoverState State(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Namespace == Element.HtmlNamespace ? StateOf(element.GetAttribute("popover")) : PopoverState.None;
    }

    /// <summary>True when the element's popover visibility state is showing;
    /// the <c>:popover-open</c> pseudo-class.</summary>
    public static bool IsOpen(Element element) =>
        Popovers.TryGetValue(element, out var data) && data.OpenedAs != PopoverState.None;

    /// <summary>The <c>popover</c> IDL attribute: null without the attribute,
    /// otherwise the keyword of its state.</summary>
    public static string? Keyword(Element element) => State(element) switch
    {
        PopoverState.Auto => "auto",
        PopoverState.Manual => "manual",
        _ => null,
    };

    /// <summary><c>showPopover()</c>.</summary>
    public static void ShowPopover(Element element, Element? source)
    {
        ArgumentNullException.ThrowIfNull(element);
        using var reactions = new CustomElementReactionScope(element);
        Show(element, throwExceptions: true, source);
    }

    /// <summary><c>hidePopover()</c>.</summary>
    public static void HidePopover(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        using var reactions = new CustomElementReactionScope(element);
        Hide(element, fireEvents: true, throwExceptions: true, ignoreDomState: false, focusPrevious: true);
    }

    /// <summary><c>togglePopover(options)</c>. Returns whether the popover is
    /// showing afterwards.</summary>
    public static bool TogglePopover(Element element, bool? force, Element? source)
    {
        ArgumentNullException.ThrowIfNull(element);
        using var reactions = new CustomElementReactionScope(element);
        if (IsOpen(element) && force != true)
        {
            Hide(element, fireEvents: true, throwExceptions: true, ignoreDomState: false, focusPrevious: true);
        }
        else if (!IsOpen(element) && force != false)
        {
            Show(element, throwExceptions: true, source);
        }
        else
        {
            CheckValidity(element, expectedToBeShowing: IsOpen(element), throwExceptions: true);
        }

        return IsOpen(element);
    }

    /// <summary>A close request, such as the Escape key: hides the topmost
    /// auto popover. Returns true when one was open.</summary>
    public static bool CloseRequest(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!Documents.TryGetValue(document, out var popovers) || popovers.AutoStack.Count == 0)
        {
            return false;
        }

        using var reactions = new CustomElementReactionScope(document);
        Hide(popovers.AutoStack[^1], fireEvents: true, throwExceptions: false, ignoreDomState: false, focusPrevious: true);
        return true;
    }

    /// <summary>HTML §6.12.4 light dismiss for a pointer press or release at
    /// <paramref name="target"/>. Press and release in the same popover keep
    /// it, and the popovers below it, open.</summary>
    public static void LightDismiss(Document document, Node? target, bool pointerDown)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!Documents.TryGetValue(document, out var popovers) || popovers.AutoStack.Count == 0)
        {
            return;
        }

        var clicked = TopmostClickedPopover(popovers.AutoStack, target);
        if (pointerDown)
        {
            popovers.PointerDownPopover = clicked;
            return;
        }

        var same = ReferenceEquals(popovers.PointerDownPopover, clicked);
        popovers.PointerDownPopover = null;
        if (same)
        {
            using var reactions = new CustomElementReactionScope(document);
            HideAllUntil(clicked is null ? document : clicked, fireEvents: true, focusPrevious: false);
        }
    }

    /// <summary>The popover commands of a command button.</summary>
    internal static void RunCommand(Element popover, string command, Element invoker)
    {
        var open = IsOpen(popover);
        if (open && command is "hide-popover" or "toggle-popover")
        {
            Hide(popover, fireEvents: true, throwExceptions: false, ignoreDomState: false, focusPrevious: true);
        }
        else if (!open && command is "show-popover" or "toggle-popover"
            && CheckValidity(popover, expectedToBeShowing: false, throwExceptions: false))
        {
            Show(popover, throwExceptions: false, invoker);
        }
    }

    /// <summary>Hides the auto popovers that are not ancestors of
    /// <paramref name="element"/>, as showing a dialog does.</summary>
    internal static void HidePopoversOutside(Element element)
    {
        var document = element.OwnerDocument!;
        var stack = Documents.GetOrCreateValue(document).AutoStack;
        HideAllUntil(TopmostPopoverAncestor(element, stack, invoker: null) is { } ancestor ? ancestor : document, fireEvents: true, focusPrevious: false);
    }

    /// <summary>Queues an element task on the document's task queue.</summary>
    internal static void QueueTask(Document document, Action task)
    {
        if (Documents.TryGetValue(document, out var popovers))
        {
            popovers.QueueTask?.Invoke(task);
        }
    }

    /// <summary>The popover attribute changed: a showing popover whose state
    /// changes is hidden without events.</summary>
    internal static void AttributeChanged(Element element, string? oldValue, string? newValue)
    {
        if (IsOpen(element) && StateOf(oldValue) != StateOf(newValue))
        {
            Hide(element, fireEvents: false, throwExceptions: false, ignoreDomState: true, focusPrevious: false);
        }
    }

    /// <summary>HTML element removing steps: a showing popover in the removed
    /// subtree is hidden without events.</summary>
    internal static void Removed(Node removed, Document document)
    {
        if (!Documents.TryGetValue(document, out var popovers) || popovers.Showing.Count == 0)
        {
            return;
        }

        foreach (var popover in popovers.Showing.ToArray())
        {
            if (IsShadowIncludingInclusiveAncestor(removed, popover))
            {
                Hide(popover, fireEvents: false, throwExceptions: false, ignoreDomState: true, focusPrevious: false);
            }
        }
    }

    /// <summary>HTML §6.12.3 popover target attribute activation behavior of a
    /// button or input.</summary>
    internal static void TargetActivation(Element invoker, EventTarget? eventTarget)
    {
        if (TargetElement(invoker) is not { } popover)
        {
            return;
        }

        if (eventTarget is Node target && IsShadowIncludingInclusiveAncestor(popover, target)
            && IsShadowIncludingInclusiveAncestor(invoker, popover))
        {
            return;
        }

        var action = invoker.GetAttribute("popovertargetaction")?.ToLowerInvariant();
        var open = IsOpen(popover);
        if ((action == "show" && open) || (action == "hide" && !open))
        {
            return;
        }

        if (open)
        {
            Hide(popover, fireEvents: true, throwExceptions: false, ignoreDomState: false, focusPrevious: true);
        }
        else if (CheckValidity(popover, expectedToBeShowing: false, throwExceptions: false))
        {
            Show(popover, throwExceptions: false, invoker);
        }
    }

    // HTML "get the popover target element".
    private static Element? TargetElement(Element invoker)
    {
        var isButton = invoker.LocalName == "button"
            || (invoker.LocalName == "input" && HtmlFormControls.InputType(invoker) is "button" or "submit" or "image" or "reset");
        if (invoker.Namespace != Element.HtmlNamespace || !isButton || HtmlFormControls.IsActuallyDisabled(invoker)
            || (HtmlFormControls.FormOwner(invoker) is not null && HtmlFormControls.IsSubmitButton(invoker)))
        {
            return null;
        }

        return ReflectedAttributes.GetElement(invoker, "popovertarget") is { } popover && State(popover) != PopoverState.None
            ? popover
            : null;
    }

    // HTML "check popover validity". ignoreDomState lets a popover whose
    // attribute was removed, or that left the document, still be hidden.
    private static bool CheckValidity(Element element, bool expectedToBeShowing, bool throwExceptions,
        Document? expectedDocument = null, bool ignoreDomState = false)
    {
        if (!ignoreDomState && State(element) == PopoverState.None)
        {
            return throwExceptions
                ? throw DomException.Create("NotSupportedError", "The element is not a popover.")
                : false;
        }

        if (!ignoreDomState
            && (!element.IsConnectedToDocument || HtmlDialog.IsModal(element)
                || (expectedDocument is not null && !ReferenceEquals(element.OwnerDocument, expectedDocument))))
        {
            return throwExceptions
                ? throw DomException.Create("InvalidStateError", "The popover is not connected to its document, or is a modal dialog.")

                : false;
        }

        return IsOpen(element) == expectedToBeShowing;
    }

    // HTML "show popover".
    private static void Show(Element element, bool throwExceptions, Element? invoker)
    {
        if (!CheckValidity(element, expectedToBeShowing: false, throwExceptions))
        {
            return;
        }

        var document = element.OwnerDocument!;
        var data = Popovers.GetOrCreateValue(element);
        var nested = data.ShowingOrHiding;
        data.ShowingOrHiding = true;
        try
        {
            if (!nested && !FireBeforeToggle(element, "closed", "open", invoker, cancelable: true))
            {
                return;
            }

            if (!CheckValidity(element, expectedToBeShowing: false, throwExceptions, document))
            {
                return;
            }

            var popovers = Documents.GetOrCreateValue(document);
            var originalState = State(element);
            var originallyFocused = document.FocusedElement;
            var restoreFocus = false;
            if (originalState == PopoverState.Auto)
            {
                var ancestor = TopmostPopoverAncestor(element, popovers.AutoStack, invoker);
                HideAllUntil(ancestor is null ? document : ancestor, fireEvents: true, focusPrevious: false);
                if (State(element) != originalState)
                {
                    if (throwExceptions)
                    {
                        throw DomException.Create("InvalidStateError", "The popover attribute changed while other popovers were hidden.");
                    }

                    return;
                }

                if (!CheckValidity(element, expectedToBeShowing: false, throwExceptions, document))
                {
                    return;
                }

                restoreFocus = popovers.AutoStack.Count == 0;
                popovers.AutoStack.Add(element);
            }

            SetOpenedAs(element, data, popovers, originalState);
            data.PreviouslyFocused = null;
            FocusingSteps(element);
            if (restoreFocus && State(element) != PopoverState.None)
            {
                data.PreviouslyFocused = originallyFocused;
            }

            QueueToggleEvent(popovers, element, data, "closed", "open", invoker);
        }
        finally
        {
            if (!nested)
            {
                data.ShowingOrHiding = false;
            }
        }
    }

    // HTML "hide popover algorithm".
    private static void Hide(Element element, bool fireEvents, bool throwExceptions, bool ignoreDomState, bool focusPrevious)
    {
        if (!CheckValidity(element, expectedToBeShowing: true, throwExceptions, ignoreDomState: ignoreDomState))
        {
            return;
        }

        var document = element.OwnerDocument!;
        var popovers = Documents.GetOrCreateValue(document);
        var data = Popovers.GetOrCreateValue(element);
        var nested = data.ShowingOrHiding;
        data.ShowingOrHiding = true;
        fireEvents &= !nested;
        try
        {
            if (data.OpenedAs == PopoverState.Auto)
            {
                HideAllUntil(element, fireEvents, focusPrevious);
                if (!CheckValidity(element, expectedToBeShowing: true, throwExceptions, ignoreDomState: ignoreDomState))
                {
                    return;
                }
            }

            var wasTopmost = popovers.AutoStack.Count > 0 && ReferenceEquals(popovers.AutoStack[^1], element);
            if (fireEvents)
            {
                FireBeforeToggle(element, "open", "closed", source: null, cancelable: false);
                if (wasTopmost && popovers.AutoStack.Count > 0 && !ReferenceEquals(popovers.AutoStack[^1], element))
                {
                    HideAllUntil(element, fireEvents: false, focusPrevious);
                }

                if (!CheckValidity(element, expectedToBeShowing: true, throwExceptions, ignoreDomState: ignoreDomState))
                {
                    return;
                }

                QueueToggleEvent(popovers, element, data, "open", "closed", source: null);
            }

            popovers.AutoStack.Remove(element);
            SetOpenedAs(element, data, popovers, PopoverState.None);
            if (data.PreviouslyFocused is { } previous)
            {
                data.PreviouslyFocused = null;
                if (focusPrevious && HtmlFocus.HoldsFocus(element))
                {
                    HtmlFocus.Focus(previous);
                }
            }
        }
        finally
        {
            if (!nested)
            {
                data.ShowingOrHiding = false;
            }
        }
    }

    // HTML popover focusing steps: only an autofocus element takes focus.
    private static void FocusingSteps(Element element)
    {
        if (element.LocalName == "dialog")
        {
            HtmlDialog.FocusingSteps(element);
            return;
        }

        var control = element.HasAttribute("autofocus") ? element : HtmlFocus.AutofocusDelegate(element);
        if (control is not null)
        {
            HtmlFocus.Focus(control);
        }
    }

    // HTML "hide all popovers until". Each pass hides at least one popover or
    // stops, and repeat passes fire no events, so script cannot keep it going.
    private static void HideAllUntil(Node endpoint, bool fireEvents, bool focusPrevious)
    {
        if (endpoint is Element element && !IsOpen(element))
        {
            return;
        }

        var document = endpoint as Document ?? endpoint.OwnerDocument!;
        var stack = Documents.GetOrCreateValue(document).AutoStack;
        if (endpoint is Element target)
        {
            bool repeat;
            do
            {
                var index = stack.IndexOf(target);
                if (index < 0)
                {
                    break;
                }

                var lastToHide = index + 1 < stack.Count ? stack[index + 1] : null;
                while (lastToHide is not null && IsOpen(lastToHide) && stack.Count > 0)
                {
                    HideTopmost(stack, fireEvents, focusPrevious);
                }

                index = stack.IndexOf(target);
                repeat = index >= 0 && index < stack.Count - 1;
                fireEvents = false;
            }
            while (repeat);

            if (stack.Contains(target))
            {
                return;
            }
        }

        while (stack.Count > 0)
        {
            HideTopmost(stack, fireEvents, focusPrevious);
        }
    }

    private static void HideTopmost(List<Element> stack, bool fireEvents, bool focusPrevious)
    {
        var top = stack[^1];
        Hide(top, fireEvents, throwExceptions: false, ignoreDomState: false, focusPrevious);
        if (stack.Count > 0 && ReferenceEquals(stack[^1], top))
        {
            // A popover that could not be hidden normally still leaves the stack.
            Hide(top, fireEvents: false, throwExceptions: false, ignoreDomState: true, focusPrevious: false);
        }
    }

    // HTML "topmost popover ancestor" for a new auto popover.
    private static Element? TopmostPopoverAncestor(Element popover, List<Element> stack, Element? invoker)
    {
        Element? topmost = null;

        void Check(Node? candidate)
        {
            if (NearestOpenAutoPopover(candidate) is not { } ancestor || ReferenceEquals(ancestor, popover))
            {
                return;
            }

            var position = stack.IndexOf(ancestor);
            if (position >= 0 && (topmost is null || stack.IndexOf(topmost) < position))
            {
                topmost = ancestor;
            }
        }

        Check(FlatParent(popover));
        Check(invoker);
        return topmost;
    }

    // HTML "topmost clicked popover": the higher of the nearest open auto
    // popover around the target and the open auto popover of the nearest
    // popover target button around it.
    private static Element? TopmostClickedPopover(List<Element> stack, Node? target)
    {
        var clicked = NearestOpenAutoPopover(target);
        Element? invoked = null;
        for (var node = target; node is not null; node = FlatParent(node))
        {
            if (node is Element element && TargetElement(element) is { } popover
                && State(popover) == PopoverState.Auto && IsOpen(popover))
            {
                invoked = popover;
                break;
            }
        }

        return Position(clicked) > Position(invoked) ? clicked : invoked;

        int Position(Element? popover) => popover is null ? -1 : stack.IndexOf(popover);
    }

    private static Element? NearestOpenAutoPopover(Node? node)
    {
        for (; node is not null; node = FlatParent(node))
        {
            if (node is Element element && Popovers.TryGetValue(element, out var data) && data.OpenedAs == PopoverState.Auto)
            {
                return element;
            }
        }

        return null;
    }

    private static Node? FlatParent(Node node) => node.ParentNode is ShadowRoot root ? root.Host : node.ParentNode;

    private static bool IsShadowIncludingInclusiveAncestor(Node ancestor, Node node)
    {
        for (Node? current = node; current is not null; current = current.ParentNode ?? (current as ShadowRoot)?.Host)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static bool FireBeforeToggle(Element element, string oldState, string newState, Element? source, bool cancelable)
    {
        var @event = new ToggleEvent("beforetoggle", new EventInit(Cancelable: cancelable))
        {
            OldState = oldState,
            NewState = newState,
            Source = source,
            IsTrusted = true,
        };
        return element.DispatchEvent(@event);
    }

    // HTML "queue a popover toggle event task": a pending toggle event keeps
    // its old state and is replaced, so quick changes coalesce into one event.
    private static void QueueToggleEvent(DocumentPopovers popovers, Element element, PopoverData data,
        string oldState, string newState, Element? source)
    {
        if (data.PendingToggle is { } pending)
        {
            oldState = pending.OldState;
            pending.Cancelled = true;
        }

        var task = new PendingToggle(oldState);
        data.PendingToggle = task;
        popovers.QueueTask?.Invoke(() =>
        {
            if (task.Cancelled)
            {
                return;
            }

            data.PendingToggle = null;
            element.DispatchEvent(new ToggleEvent("toggle")
            {
                OldState = task.OldState,
                NewState = newState,
                Source = source,
                IsTrusted = true,
            });
        });
    }

    private static void SetOpenedAs(Element element, PopoverData data, DocumentPopovers popovers, PopoverState state)
    {
        if (data.OpenedAs == state)
        {
            return;
        }

        data.OpenedAs = state;
        if (state == PopoverState.None)
        {
            popovers.Showing.Remove(element);
        }
        else
        {
            popovers.Showing.Add(element);
        }

        element.NoteStatePseudoClassChange(ElementStatePseudoClass.PopoverOpen);
    }

    private static PopoverState StateOf(string? value) =>
        value is null ? PopoverState.None
        : value.Length == 0 || value.Equals("auto", StringComparison.OrdinalIgnoreCase) ? PopoverState.Auto
        : PopoverState.Manual;

    private sealed class PopoverData
    {
        /// <summary>None while hidden; the attribute state it was shown in
        /// while showing.</summary>
        public PopoverState OpenedAs { get; set; }

        public bool ShowingOrHiding { get; set; }

        public PendingToggle? PendingToggle { get; set; }

        /// <summary>The element focused before the bottom auto popover
        /// opened, focused again when it hides.</summary>
        public Element? PreviouslyFocused { get; set; }
    }

    private sealed class PendingToggle(string oldState)
    {
        public string OldState { get; } = oldState;

        public bool Cancelled { get; set; }
    }

    private sealed class DocumentPopovers
    {
        public List<Element> AutoStack { get; } = [];

        public HashSet<Element> Showing { get; } = new(ReferenceEqualityComparer.Instance);

        public Element? PointerDownPopover { get; set; }

        public Action<Action>? QueueTask { get; set; }
    }
}
