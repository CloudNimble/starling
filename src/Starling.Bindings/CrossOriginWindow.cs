// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Runtime.CompilerServices;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// HTML §7.2.3 cross-origin objects: what script sees of a window whose document is
/// not same origin with its own. The object lives in the accessing realm and has no
/// prototype. It exposes only the cross-origin-safe members the engine implements:
/// <c>window</c>, <c>self</c>, <c>frames</c>, <c>length</c>, <c>top</c>, <c>parent</c>,
/// <c>opener</c>, <c>closed</c>, <c>postMessage</c> and the child frames by index.
/// Any other access throws a <c>SecurityError</c>.
/// </summary>
internal static class CrossOriginWindow
{
    private static readonly ConditionalWeakTable<JsRealm, Dictionary<object, JsObject>> Cache = [];

    private static readonly string[] AttributeNames = ["window", "self", "frames", "length", "top", "parent", "opener", "closed"];

    private static readonly string[] MethodNames = ["postMessage"];

    /// <summary>The cross-origin view of <paramref name="target"/> from
    /// <paramref name="accessor"/>, the same object on each call.</summary>
    public static JsObject For(JsRealm accessor, IFrameBinding.WindowRef target)
    {
        var views = Cache.GetValue(accessor, static _ => []);
        if (!views.TryGetValue(target.Identity, out var view))
        {
            view = Create(accessor, target);
            views[target.Identity] = view;
        }

        return view;
    }

    private static JsObject Create(JsRealm realm, IFrameBinding.WindowRef target)
    {
        var shadow = new JsObject(null);
        var handler = new JsObject(null);
        JsObject? proxy = null;
        var functions = new Dictionary<string, JsObject>(StringComparer.Ordinal);

        JsObject Function(string key, int length, Func<JsValue[], JsValue> body)
        {
            if (!functions.TryGetValue(key, out var function))
            {
                function = new JsNativeFunction(realm, key, length, (_, args) => body(args), isConstructor: false);
                functions[key] = function;
            }

            return function;
        }

        JsValue Attribute(string name) => name switch
        {
            "window" or "self" or "frames" => JsValue.Object(proxy!),
            "length" => JsValue.Number(target.ChildCount()),
            "top" => IFrameBinding.WindowValue(realm, target.Top()),
            "parent" => IFrameBinding.WindowValue(realm, target.Parent()),
            "closed" => JsValue.Boolean(target.IsClosed),
            _ => JsValue.Null,
        };

        // HTML CrossOriginGetOwnPropertyHelper and CrossOriginPropertyFallback.
        PropertyDescriptor? Describe(JsValue key)
        {
            if (key.IsSymbol)
            {
                var symbol = key.AsSymbol;
                return symbol == SymbolCtor.ToStringTag || symbol == SymbolCtor.HasInstance || symbol == SymbolCtor.IsConcatSpreadable
                    ? PropertyDescriptor.Data(JsValue.Undefined, writable: false, enumerable: false, configurable: true)
                    : null;
            }

            var name = JsValue.ToStringValue(key);
            if (IsIndex(name, out var index))
            {
                return target.Child(index) is { } child
                    ? PropertyDescriptor.Data(IFrameBinding.WindowValue(realm, child), writable: false, enumerable: false, configurable: true)
                    : null;
            }

            if (Array.IndexOf(MethodNames, name) >= 0)
            {
                return PropertyDescriptor.Data(
                    JsValue.Object(Function(name, 1, args => MessagingBinding.PostMessage(realm, target.Realm(), args))),
                    writable: false, enumerable: false, configurable: true);
            }

            if (Array.IndexOf(AttributeNames, name) >= 0)
            {
                var getter = Function("get " + name, 0, _ => Attribute(name));
                return PropertyDescriptor.Accessor(getter, null, enumerable: false, configurable: true);
            }

            return name == "then" ? PropertyDescriptor.Data(JsValue.Undefined, writable: false, enumerable: false, configurable: true) : null;
        }

        JsThrow Denied(JsValue key) =>
            DomExceptionBinding.Throw(realm, "SecurityError",
                $"Blocked a frame from accessing property '{(key.IsSymbol ? key.AsSymbol.ToString() : JsValue.ToStringValue(key))}' of a cross-origin window.");

        void Trap(string name, int length, Func<JsValue[], JsValue> body) =>
            handler.DefineOwnProperty(name, PropertyDescriptor.Data(
                JsValue.Object(new JsNativeFunction(realm, name, length, (_, args) => body(args), isConstructor: false)),
                writable: false, enumerable: false, configurable: false));

        static JsValue Arg(JsValue[] args, int index) => index < args.Length ? args[index] : JsValue.Undefined;

        Trap("getPrototypeOf", 1, _ => JsValue.Null);
        Trap("setPrototypeOf", 2, args => JsValue.Boolean(Arg(args, 1).IsNull));
        Trap("isExtensible", 1, _ => JsValue.True);
        Trap("preventExtensions", 1, _ => JsValue.False);
        Trap("getOwnPropertyDescriptor", 2, args =>
        {
            var key = Arg(args, 1);
            return Describe(key) is { } descriptor ? DescriptorObject(realm, descriptor) : throw Denied(key);
        });
        Trap("defineProperty", 3, args => throw Denied(Arg(args, 1)));
        Trap("deleteProperty", 2, args => throw Denied(Arg(args, 1)));
        Trap("has", 2, args => Describe(Arg(args, 1)) is not null ? JsValue.True : throw Denied(Arg(args, 1)));
        Trap("get", 3, args =>
        {
            var key = Arg(args, 1);
            if (Describe(key) is not { } descriptor)
            {
                throw Denied(key);
            }

            return descriptor.IsAccessor ? Attribute(JsValue.ToStringValue(key)) : descriptor.Value;
        });
        Trap("set", 4, args => throw Denied(Arg(args, 1)));
        Trap("ownKeys", 1, _ =>
        {
            var keys = new List<JsValue>();
            for (var i = 0; i < target.ChildCount(); i++)
            {
                keys.Add(JsValue.String(i.ToString(CultureInfo.InvariantCulture)));
            }

            foreach (var name in AttributeNames)
            {
                keys.Add(JsValue.String(name));
            }

            foreach (var name in MethodNames)
            {
                keys.Add(JsValue.String(name));
            }

            keys.Add(JsValue.String("then"));
            keys.Add(JsValue.Symbol(SymbolCtor.ToStringTag));
            keys.Add(JsValue.Symbol(SymbolCtor.HasInstance));
            keys.Add(JsValue.Symbol(SymbolCtor.IsConcatSpreadable));
            return JsValue.Object(new JsArray(realm, keys));
        });

        proxy = new JsProxy(realm, shadow, handler);
        return proxy;
    }

    private static JsValue DescriptorObject(JsRealm realm, PropertyDescriptor descriptor)
    {
        var result = realm.NewOrdinaryObject();
        if (descriptor.IsAccessor)
        {
            result.Set("get", descriptor.Getter is null ? JsValue.Undefined : JsValue.Object(descriptor.Getter));
            result.Set("set", descriptor.Setter is null ? JsValue.Undefined : JsValue.Object(descriptor.Setter));
        }
        else
        {
            result.Set("value", descriptor.Value);
            result.Set("writable", JsValue.Boolean(descriptor.Writable));
        }

        result.Set("enumerable", JsValue.Boolean(descriptor.Enumerable));
        result.Set("configurable", JsValue.Boolean(descriptor.Configurable));
        return JsValue.Object(result);
    }

    private static bool IsIndex(string name, out int index) =>
        JsArray.IsArrayIndex(name, out var value) & (index = value <= int.MaxValue ? (int)value : -1) >= 0;
}
