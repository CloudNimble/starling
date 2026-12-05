// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Events;

/// <summary>CloseEvent, which a WebSocket fires when its connection closes
/// (WebSockets Standard).</summary>
public sealed class CloseEvent : Event
{
    public CloseEvent(string type, EventInit init = default) : base(type, init) { }

    public bool WasClean { get; init; }

    public ushort Code { get; init; }

    public string Reason { get; init; } = string.Empty;
}
