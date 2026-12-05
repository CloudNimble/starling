// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class EventsBindings
{
    private static partial Func<AnimationEvent> ConstructAnimationEvent(JsRealm realm, JsValue[] args)
    {
        var (type, init) = Arguments(realm, args);
        var eventInit = EventTargetBinding.ReadInit(init);
        var animationName = EventTargetBinding.StrOf(init, "animationName");
        var elapsedTime = EventTargetBinding.NumOf(init, "elapsedTime");
        var pseudoElement = EventTargetBinding.StrOf(init, "pseudoElement");
        return () => new AnimationEvent(type, eventInit)
        {
            AnimationName = animationName,
            ElapsedTime = elapsedTime,
            PseudoElement = pseudoElement,
        };
    }

    private static partial Func<TransitionEvent> ConstructTransitionEvent(JsRealm realm, JsValue[] args)
    {
        var (type, init) = Arguments(realm, args);
        var eventInit = EventTargetBinding.ReadInit(init);
        var propertyName = EventTargetBinding.StrOf(init, "propertyName");
        var elapsedTime = EventTargetBinding.NumOf(init, "elapsedTime");
        var pseudoElement = EventTargetBinding.StrOf(init, "pseudoElement");
        return () => new TransitionEvent(type, eventInit)
        {
            PropertyName = propertyName,
            ElapsedTime = elapsedTime,
            PseudoElement = pseudoElement,
        };
    }

    private static (string Type, JsValue Init) Arguments(JsRealm realm, JsValue[] args)
    {
        var type = IdlMarshal.Argument(args, 0);
        if (type.IsUndefined)
        {
            throw new JsThrow(realm.NewTypeError("Event constructor requires a type"));
        }
        return (IdlMarshal.ToDomString(realm, type), IdlMarshal.Argument(args, 1));
    }
}
