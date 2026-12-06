// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Dom;

internal static class EventDispatch
{
    // Events that script or activation behavior causes fire inside the script or dispatch that caused them, so
    // they need no host dispatch.
    public static readonly Action<EventTarget, Event> Direct = static (target, evt) => target.DispatchEvent(evt);
}
