// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Events;

/// <summary>UI Events legacy <c>TextEvent</c>. Script makes one with
/// <c>document.createEvent("TextEvent")</c>; it has no constructor.</summary>
public sealed class TextEvent : UiEvent
{
    public TextEvent(string type, EventInit init = default) : base(type, init) { }

    public string Data { get; private set; } = string.Empty;

    /// <summary>UI Events <c>initTextEvent()</c>. Does nothing while the event is dispatched.</summary>
    public void InitTextEvent(string type, bool bubbles, bool cancelable, EventTarget? view, string data)
    {
        if (DispatchFlag)
        {
            return;
        }

        InitUiEvent(type, bubbles, cancelable, view, 0);
        Data = data;
    }
}
