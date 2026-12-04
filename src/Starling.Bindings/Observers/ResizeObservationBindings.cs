// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Bindings.Observers;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Js.Runtime;

namespace Starling.Bindings;

internal static partial class ResizeObservationBindings
{
    private static readonly ConditionalWeakTable<ResizeObserver, ResizeObserverCallbackAdapter> Callbacks = new();

    // [SameObject]-style identity for the entry's rect and size arrays.
    private sealed class EntryValues
    {
        public JsValue ContentRect, BorderBoxSize, ContentBoxSize, DevicePixelContentBoxSize;
    }

    private static readonly ConditionalWeakTable<ResizeObserverEntry, EntryValues> Values = new();

    private static partial Func<ResizeObserver> ConstructResizeObserver(JsRealm realm, ResizeObserverCallbackAdapter callback) => () =>
    {
        var observer = new ResizeObserver();
        Callbacks.Add(observer, callback);
        ResizeObserverBinding.Register(realm, observer);
        return observer;
    };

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

    private static EntryValues ValuesFor(JsRealm realm, ResizeObserverEntry entry) => Values.GetValue(entry, e =>
    {
        JsValue Sizes(ResizeObserverSize size) => IdlMarshal.FrozenArray(realm, [IdlInterfaces.Wrap(realm, size)]);
        return new EntryValues
        {
            ContentRect = JsValue.Object(NodeBindings.BuildDomRect(realm, e.ContentRect)),
            BorderBoxSize = Sizes(e.BorderBoxSize),
            ContentBoxSize = Sizes(e.ContentBoxSize),
            DevicePixelContentBoxSize = Sizes(e.DevicePixelContentBoxSize),
        };
    });

    private static partial JsValue ResizeObserverEntryContentRect(JsRealm realm, ResizeObserverEntry self, JsObject wrapper) => ValuesFor(realm, self).ContentRect;
    private static partial JsValue ResizeObserverEntryBorderBoxSize(JsRealm realm, ResizeObserverEntry self, JsObject wrapper) => ValuesFor(realm, self).BorderBoxSize;
    private static partial JsValue ResizeObserverEntryContentBoxSize(JsRealm realm, ResizeObserverEntry self, JsObject wrapper) => ValuesFor(realm, self).ContentBoxSize;
    private static partial JsValue ResizeObserverEntryDevicePixelContentBoxSize(JsRealm realm, ResizeObserverEntry self, JsObject wrapper) => ValuesFor(realm, self).DevicePixelContentBoxSize;

    /// <summary>Resize Observer 1 §3.4.5 step 2.4: invoke the observer's callback.</summary>
    internal static void Deliver(ResizeObserver observer, IReadOnlyList<ResizeObserverEntry> entries)
    {
        if (!Callbacks.TryGetValue(observer, out var callback))
        {
            return;
        }

        var realm = callback.Realm;
        var batch = new JsValue[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            batch[i] = IdlInterfaces.Wrap(realm, entries[i]);
        }

        callback.InvokeAndReport(IdlInterfaces.Wrap(realm, observer), batch, observer);
    }
}
