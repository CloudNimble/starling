using System.Runtime.CompilerServices;
using Starling.Css.FontLoading;
using Starling.Dom;
using Starling.Js.Runtime;
using FontFaceModel = Starling.Css.FontLoading.FontFace;

namespace Starling.Bindings;

/// <summary>
/// CSS Font Loading 3 §3–§4 JS surface: <c>document.fonts</c> (a
/// <c>FontFaceSet</c>) plus the global <c>FontFace</c> constructor. The set is
/// seeded per-document from the <c>@font-face</c> rules in the document's
/// <c>&lt;style&gt;</c> sheets (each seeded face is marked loaded — the engine's
/// real async fetch happens during layout); scripts can also construct
/// <c>FontFace</c> objects and <c>add</c> them.
/// </summary>
internal static class FontFaceBinding
{
    private static readonly ConditionalWeakTable<JsRealm, ConditionalWeakTable<FontFaceModel, JsObject>> Wrappers = new();
    private static readonly ConditionalWeakTable<JsRealm, JsObject> Prototypes = new();

    public static void Install(JsRealm realm, Document document)
    {
        ArgumentNullException.ThrowIfNull(realm);
        ArgumentNullException.ThrowIfNull(document);

        InstallFontFaceConstructor(realm);

        // document.fonts — built once per document, reflecting the live set.
        if (realm.DocumentPrototype is { } docProto)
        {
            EventTargetBinding.DefineAccessor(realm, docProto, "fonts", (thisV, _) =>
            {
                var doc = DomWrappers.UnwrapDocument(thisV) ?? document;
                return JsValue.Object(BuildFontFaceSet(realm, FontFaceSet.ForDocument(doc)));
            });
        }
    }

    private static JsObject BuildFontFaceSet(JsRealm realm, FontFaceSet set)
    {
        var obj = new JsObject(realm.ObjectPrototype);

        EventTargetBinding.DefineAccessor(realm, obj, "size", (_, _) => JsValue.Number(set.Count));
        FontFaceBindings.InstallFontFaceSet(realm, obj, set);
        obj.DefineOwnProperty("onloading", PropertyDescriptor.Data(JsValue.Null, writable: true, enumerable: true, configurable: true));
        obj.DefineOwnProperty("onloadingdone", PropertyDescriptor.Data(JsValue.Null, writable: true, enumerable: true, configurable: true));

        EventTargetBinding.DefineMethod(realm, obj, "has", (_, args) =>
            JsValue.Boolean(IdlInterfaces.Unwrap<FontFaceModel>(IdlMarshal.Argument(args, 0)) is { } face && set.Has(face)), length: 1);

        EventTargetBinding.DefineMethod(realm, obj, "forEach", (_, args) =>
        {
            if (args.Length == 0 || !AbstractOperations.IsCallable(args[0]))
            {
                return JsValue.Undefined;
            }

            foreach (var face in set.Faces)
            {
                var js = JsValue.Object(BuildFontFace(realm, face));
                AbstractOperations.Call(realm.ActiveVm, args[0], JsValue.Undefined, new[] { js, js, JsValue.Object(obj) });
            }
            return JsValue.Undefined;
        }, length: 1);

        // EventTarget surface — inert (no loading/loadingdone events fired yet).
        foreach (var m in new[] { "addEventListener", "removeEventListener" })
        {
            EventTargetBinding.DefineMethod(realm, obj, m, (_, _) => JsValue.Undefined, length: 2);
        }

        return obj;
    }

    private static void InstallFontFaceConstructor(JsRealm realm)
    {
        var prototype = new JsObject(realm.ObjectPrototype);
        Prototypes.AddOrUpdate(realm, prototype);
        var ctor = new JsNativeFunction(realm, "FontFace", 2, (newTarget, args) =>
        {
            IdlInterfaces.RequireNew(realm, newTarget, "FontFace");
            if (args.Length < 2)
            {
                throw new JsThrow(realm.NewTypeError("FontFace requires family and source arguments"));
            }

            var family = IdlMarshal.ToDomString(realm, args[0]);
            var source = IdlMarshal.ToDomString(realm, args[1]);
            var desc = args.Length > 2 && args[2].IsObject ? args[2].AsObject : null;

            var face = new FontFaceModel(
                family: family,
                source: source,
                style: DescOr(desc, "style", "normal"),
                weight: DescOr(desc, "weight", "normal"),
                stretch: DescOr(desc, "stretch", "normal"),
                unicodeRange: DescOr(desc, "unicodeRange", "U+0-10FFFF"));
            var wrapper = BuildFontFace(realm, face);
            wrapper.SetPrototypeOf(IdlInterfaces.NewTargetPrototype(realm, newTarget, "FontFace", prototype));
            return JsValue.Object(wrapper);
        }, isConstructor: true);
        ctor.DefineOwnProperty("prototype",
            PropertyDescriptor.Data(JsValue.Object(prototype), writable: false, enumerable: false, configurable: false));
        prototype.DefineOwnProperty("constructor",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));

        realm.GlobalObject.DefineOwnProperty("FontFace",
            PropertyDescriptor.Data(JsValue.Object(ctor), writable: true, enumerable: false, configurable: true));
    }

    internal static JsObject BuildFontFace(JsRealm realm, FontFaceModel face)
    {
        return Wrappers.GetOrCreateValue(realm).GetValue(face, model =>
        {
            var prototype = Prototypes.TryGetValue(realm, out var installed) ? installed : realm.ObjectPrototype;
            var wrapper = new IdlInterfaces.PlatformObject(realm, prototype, model);
            FontFaceBindings.InstallFontFace(realm, wrapper, model);
            return wrapper;
        });
    }

    private static string DescOr(JsObject? desc, string name, string fallback)
    {
        if (desc is null)
        {
            return fallback;
        }

        var v = desc.Get(name);
        return v.IsNullish ? fallback : JsValue.ToStringValue(v);
    }
}

internal static partial class FontFaceBindings
{
    private static partial JsValue FontFaceSetAdd(JsRealm realm, FontFaceSet self, JsObject wrapper, JsValue[] args)
    {
        if (IdlInterfaces.Unwrap<FontFaceModel>(IdlMarshal.Argument(args, 0)) is { } face)
        {
            self.Add(face);
        }

        return JsValue.Object(wrapper);
    }

    private static partial JsValue FontFaceSetDelete(JsRealm realm, FontFaceSet self, JsObject wrapper, JsValue[] args) =>
        JsValue.Boolean(IdlInterfaces.Unwrap<FontFaceModel>(IdlMarshal.Argument(args, 0)) is { } face && self.Delete(face));

    private static partial JsValue FontFaceLoad(JsRealm realm, FontFaceModel self, JsObject wrapper)
    {
        self.Load();
        return FetchBinding.ResolvedPromise(realm, JsValue.Object(wrapper));
    }

    private static partial JsValue FontFaceLoaded(JsRealm realm, FontFaceModel self, JsObject wrapper) =>
        FetchBinding.ResolvedPromise(realm, JsValue.Object(wrapper));

    private static partial JsValue FontFaceSetReady(JsRealm realm, FontFaceSet self, JsObject wrapper) =>
        FetchBinding.ResolvedPromise(realm, JsValue.Object(wrapper));

    private static partial JsValue FontFaceSetLoad(JsRealm realm, FontFaceSet self, JsObject wrapper, string font, string text)
    {
        var matched = new List<JsValue>();
        foreach (var face in self.LoadMatching(font))
        {
            matched.Add(JsValue.Object(FontFaceBinding.BuildFontFace(realm, face)));
        }

        return FetchBinding.ResolvedPromise(realm, JsValue.Object(new JsArray(realm, matched)));
    }
}
