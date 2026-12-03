// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class EventsBindings
{
    private static partial AnimationEvent ConstructAnimationEvent(JsRealm realm, JsValue[] args)
    {
        var (type, init) = Arguments(realm, args);
        return new(type, EventTargetBinding.ReadInit(init))
        {
            AnimationName = EventTargetBinding.StrOf(init, "animationName"),
            ElapsedTime = EventTargetBinding.NumOf(init, "elapsedTime"),
            PseudoElement = EventTargetBinding.StrOf(init, "pseudoElement")
        };
    }

    private static partial TransitionEvent ConstructTransitionEvent(JsRealm realm, JsValue[] args)
    {
        var (type, init) = Arguments(realm, args);
        return new(type, EventTargetBinding.ReadInit(init))
        {
            PropertyName = EventTargetBinding.StrOf(init, "propertyName"),
            ElapsedTime = EventTargetBinding.NumOf(init, "elapsedTime"),
            PseudoElement = EventTargetBinding.StrOf(init, "pseudoElement")
        };
    }

    private static (string Type, JsValue Init) Arguments(JsRealm realm, JsValue[] args)
    {
        var type = IdlMarshal.Argument(args, 0);
        if (type.IsUndefined)
        {
            throw new JsThrow(realm.NewTypeError("Event constructor requires a type"));
        }
        return (JsValue.ToStringValue(type), IdlMarshal.Argument(args, 1));
    }
}
