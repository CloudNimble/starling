// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class ResizeObservationBindings
{
    private static readonly ConditionalWeakTable<ResizeObserver, JsValueBox> Callbacks = new();

    private static partial ResizeObserver ConstructResizeObserver(JsRealm realm, JsValue[] args)
    {
        var callback = ObserverCallback.Require(realm, args, "ResizeObserver");
        var observer = new ResizeObserver();
        Callbacks.Add(observer, new(callback));
        return observer;
    }

    private static partial JsValue ResizeObserverObserve(JsRealm realm, ResizeObserver self, JsValue[] args)
    {
        var target = IdlMarshal.ToInterface<Element>(realm, IdlMarshal.Argument(args, 0), "Element");
        var options = IdlMarshal.Argument(args, 1);
        var box = options.IsObject ? options.AsObject.Get("box") : JsValue.Undefined;
        self.Observe(target, (box.IsUndefined ? "content-box" : JsValue.ToStringValue(box)) switch
        {
            "content-box" => ResizeBox.Content,
            "border-box" => ResizeBox.Border,
            "device-pixel-content-box" => ResizeBox.DevicePixelContent,
            _ => throw new JsThrow(realm.NewTypeError("ResizeObserver.observe: invalid box option"))
        });
        return JsValue.Undefined;
    }
}
