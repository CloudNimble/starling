// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Events;

/// <summary>
/// The pointer capture state of one document, as
/// [Pointer Events §10](https://w3c.github.io/pointerevents/#pointer-capture) keeps it per pointer:
/// the pending pointer capture target override and the pointer capture target override.
/// </summary>
/// <remarks>The mouse is the one pointer Starling knows, so <see cref="PointerEvent.MousePointerId"/>
/// is the only active pointer. Its input source reports whether a button is held.</remarks>
public sealed class PointerCaptureState
{
    private Element? _pending;
    private Element? _current;
    private bool _buttonsActive;

    public static bool IsActivePointer(int pointerId) => pointerId == PointerEvent.MousePointerId;

    /// <summary>Records whether the mouse is in the active buttons state, which
    /// <c>setPointerCapture</c> requires.</summary>
    public void SetButtonsActive(bool active) => _buttonsActive = active;

    /// <summary>The element that receives the pointer's events instead of the hit-test target, or null.</summary>
    public Element? CaptureTarget => _current;

    internal Element? Pending(int pointerId) => IsActivePointer(pointerId) ? _pending : null;

    internal void Set(int pointerId, Element element)
    {
        if (!IsActivePointer(pointerId))
        {
            throw DomException.Create("NotFoundError", $"No active pointer has id {pointerId}.");
        }

        if (!element.IsConnected)
        {
            throw DomException.Create("InvalidStateError", "The element is not connected.");
        }

        if (_buttonsActive)
        {
            _pending = element;
        }
    }

    internal void Release(int pointerId, Element element)
    {
        if (!IsActivePointer(pointerId))
        {
            throw DomException.Create("NotFoundError", $"No active pointer has id {pointerId}.");
        }

        if (ReferenceEquals(_pending, element))
        {
            _pending = null;
        }
    }

    /// <summary>The implicit release after <c>pointerup</c> or <c>pointercancel</c>.</summary>
    public void ReleaseImplicitly() => _pending = null;

    /// <summary>[Pointer Events] "process pending pointer capture". Returns the
    /// <c>lostpointercapture</c> and <c>gotpointercapture</c> events to fire, in
    /// order. A capture target that left the document loses capture at the document.</summary>
    public IReadOnlyList<(EventTarget Target, string Type)> ProcessPending(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_pending is { IsConnected: false })
        {
            _pending = null;
        }

        if (ReferenceEquals(_current, _pending))
        {
            return [];
        }

        var events = new List<(EventTarget, string)>(2);
        if (_current is not null)
        {
            events.Add((_current.IsConnected ? _current : document, "lostpointercapture"));
        }

        if (_pending is not null)
        {
            events.Add((_pending, "gotpointercapture"));
        }

        _current = _pending;
        return events;
    }
}

public static class ElementPointerCapture
{
    extension(Element element)
    {
        /// <summary>[Pointer Events] <c>setPointerCapture</c>. Throws NotFoundError for an
        /// inactive pointer and InvalidStateError for a disconnected element. Takes effect
        /// only while a button is held.</summary>
        public void SetPointerCapture(int pointerId) => State(element).Set(pointerId, element);

        public void ReleasePointerCapture(int pointerId) => State(element).Release(pointerId, element);

        public bool HasPointerCapture(int pointerId) => ReferenceEquals(State(element).Pending(pointerId), element);
    }

    private static PointerCaptureState State(Element element) =>
        (element.OwnerDocument ?? throw DomException.Create("InvalidStateError", "The element has no document.")).PointerCapture;
}
