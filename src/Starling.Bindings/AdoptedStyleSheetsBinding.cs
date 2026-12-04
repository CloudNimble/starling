// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Css.Cssom;
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// The <c>adoptedStyleSheets</c> attribute of the DocumentOrShadowRoot mixin
/// (CSSOM §6.1.4): an <c>ObservableArray&lt;CSSStyleSheet&gt;</c> (Web IDL §3.10)
/// over <see cref="DocumentOrShadowRoot"/>. Each root wrapper has one array,
/// a proxy over an Array. Its traps validate and apply every indexed write,
/// <c>length</c> write and deletion, so the root's sheet list is the one the
/// cascade reads.
/// </summary>
internal static class AdoptedStyleSheetsBinding
{
    private sealed record ObservableArray(JsProxy Proxy, JsArray Target);

    private static readonly ConditionalWeakTable<JsObject, ObservableArray> Arrays = new();

    public static JsValue Get(JsRealm realm, Node root, JsObject rootWrapper)
    {
        var array = Arrays.GetValue(rootWrapper, _ => CreateArray(realm, root));
        Sync(realm, array.Target, DocumentOrShadowRoot.GetAdoptedStyleSheets(root));
        return JsValue.Object(array.Proxy);
    }

    /// <summary>The attribute setter: converts an iterable to
    /// <c>sequence&lt;CSSStyleSheet&gt;</c> and replaces the list.</summary>
    public static void Set(JsRealm realm, Node root, JsObject rootWrapper, JsValue value)
    {
        if (!value.IsObject)
        {
            throw new JsThrow(realm.NewTypeError("The value is not iterable."));
        }

        var vm = realm.ActiveVm;
        var record = AbstractOperations.GetIterator(realm, vm, value);
        var sheets = new List<CssomStyleSheet>();
        while (AbstractOperations.IteratorStep(realm, vm, ref record) is { } step)
        {
            sheets.Add(ToSheet(realm, AbstractOperations.IteratorValue(vm, step)));
        }

        Apply(realm, root, sheets);
        if (Arrays.TryGetValue(rootWrapper, out var array))
        {
            Sync(realm, array.Target, sheets);
        }
    }

    private static ObservableArray CreateArray(JsRealm realm, Node root)
    {
        var target = new JsArray(realm);
        var handler = new JsObject(realm.ObjectPrototype);
        Trap(realm, handler, "set", 4, args => Write(realm, root, args[0], args[1], args[2], viaDefine: false));
        Trap(realm, handler, "defineProperty", 3, args =>
        {
            var descriptor = args[2];
            if (!descriptor.IsObject || !descriptor.AsObject.Has("value"))
            {
                // Accessors are not allowed on an index or on length.
                return IsIndexOrLength(args[1]) ? false : DefineOnTarget(realm, args);
            }

            return Write(realm, root, args[0], args[1], descriptor.AsObject.Get("value"), viaDefine: true);
        });
        Trap(realm, handler, "deleteProperty", 2, args =>
        {
            var key = args[1];
            if (key.IsString && JsArray.IsArrayIndex(key.AsString, out var index))
            {
                var sheets = DocumentOrShadowRoot.GetAdoptedStyleSheets(root);
                if (index != sheets.Count - 1)
                {
                    return false;
                }

                var shorter = sheets.Take(sheets.Count - 1).ToList();
                Apply(realm, root, shorter);
                Sync(realm, (JsArray)args[0].AsObject, shorter);
                return true;
            }

            return key.IsString && key.AsString == "length" ? false : args[0].AsObject.Delete(AbstractOperations.ToPropertyKey(key));
        });
        return new(new JsProxy(realm, target, handler), target);
    }

    private static bool Write(JsRealm realm, Node root, JsValue target, JsValue key, JsValue value, bool viaDefine)
    {
        var array = (JsArray)target.AsObject;
        var sheets = DocumentOrShadowRoot.GetAdoptedStyleSheets(root).ToList();
        if (key.IsString && JsArray.IsArrayIndex(key.AsString, out var index))
        {
            // Web IDL §3.10.3: an index past the end cannot be set.
            if (index > sheets.Count)
            {
                return false;
            }

            var sheet = ToSheet(realm, value);
            if (index == sheets.Count)
            {
                sheets.Add(sheet);
            }
            else
            {
                sheets[(int)index] = sheet;
            }
        }
        else if (key.IsString && key.AsString == "length")
        {
            var length = AbstractOperations.ToUint32(realm, value);
            if (length != AbstractOperations.ToNumber(realm, value))
            {
                throw new JsThrow(realm.NewRangeError("Invalid array length"));
            }

            if (length > sheets.Count)
            {
                return false;
            }

            sheets.RemoveRange((int)length, sheets.Count - (int)length);
        }
        else
        {
            return viaDefine
                ? array.DefineOwnProperty(AbstractOperations.ToPropertyKey(key), PropertyDescriptor.Data(value))
                : AbstractOperations.Set(realm.ActiveVm, array, AbstractOperations.ToPropertyKey(key), value);
        }

        Apply(realm, root, sheets);
        Sync(realm, array, sheets);
        return true;
    }

    private static void Apply(JsRealm realm, Node root, IReadOnlyList<CssomStyleSheet> sheets)
    {
        try
        {
            DocumentOrShadowRoot.SetAdoptedStyleSheets(root, sheets);
        }
        catch (DomException ex)
        {
            throw DomExceptionBinding.Throw(realm, ex.Name, ex.Message);
        }
    }

    private static void Sync(JsRealm realm, JsArray array, IReadOnlyList<CssomStyleSheet> sheets)
    {
        array.Set("length", JsValue.Number(sheets.Count));
        for (var i = 0; i < sheets.Count; i++)
        {
            array.Set(i.ToString(System.Globalization.CultureInfo.InvariantCulture), IdlInterfaces.Wrap(realm, sheets[i]));
        }
    }

    private static CssomStyleSheet ToSheet(JsRealm realm, JsValue value) =>
        IdlInterfaces.Unwrap<CssomStyleSheet>(value)
        ?? throw new JsThrow(realm.NewTypeError("The value is not of type 'CSSStyleSheet'."));

    private static bool IsIndexOrLength(JsValue key) =>
        key.IsString && (key.AsString == "length" || JsArray.IsArrayIndex(key.AsString, out _));

    private static bool DefineOnTarget(JsRealm realm, JsValue[] args)
    {
        var reflect = realm.GlobalObject.Get("Reflect").AsObject;
        return JsValue.ToBoolean(AbstractOperations.Call(realm.ActiveVm, reflect.Get("defineProperty"), JsValue.Object(reflect), args));
    }

    private static void Trap(JsRealm realm, JsObject handler, string name, int length, Func<JsValue[], bool> body) =>
        handler.Set(name, JsValue.Object(new JsNativeFunction(realm, name, length,
            (_, args) => JsValue.Boolean(body([.. args, .. Enumerable.Repeat(JsValue.Undefined, Math.Max(0, length - args.Length))])),
            isConstructor: false)));
}
