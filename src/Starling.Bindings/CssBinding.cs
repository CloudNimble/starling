using Starling.Css.Cascade;
using Starling.Css.PropertiesValues;
using Starling.Css.Selectors;
using Starling.Css.TypedOm;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// The <c>window.CSS</c> namespace: the CSS Typed OM 1 unit factories,
/// <c>CSS.escape</c>, <c>CSS.supports</c> and <c>CSS.registerProperty</c>.
/// <c>registerProperty</c> applies the same descriptor rules as the
/// <c>@property</c> at-rule parser.
/// </summary>
internal static class CssBinding
{
    public static void Install(JsRealm realm)
    {
        ArgumentNullException.ThrowIfNull(realm);
        var global = realm.GlobalObject;

        var css = new JsObject(realm.ObjectPrototype);

        // CSS Typed OM 1 § 4.3.2: each factory returns a new CSSUnitValue in its unit.
        TypedOmBindings.Install(realm);
        foreach (var unit in CssUnitValue.FactoryUnits)
        {
            EventTargetBinding.DefineMethod(realm, css, unit, (_, args) =>
            {
                IdlMarshal.RequireArguments(realm, args, 1, "CSS", unit);
                return IdlInterfaces.Wrap(realm, new CssUnitValue(IdlMarshal.ToDouble(realm, args[0]), unit));
            }, length: 1);
        }

        // CSSOM §2.1 — CSS.escape(ident).
        EventTargetBinding.DefineMethod(realm, css, "escape", (_, args) =>
            JsValue.String(SelectorSerializer.SerializeIdent(args.Length > 0 ? IdlMarshal.ToDomString(realm, args[0]) : string.Empty)), length: 1);

        // CSS Properties and Values API 1 §3 — CSS.registerProperty(definition).
        // Validates the descriptor and rejects duplicates; a per-realm set
        // tracks names registered in this session.
        var registered = new CustomPropertyRegistry();
        EventTargetBinding.DefineMethod(realm, css, "registerProperty", (_, args) =>
        {
            if (args.Length < 1 || !args[0].IsObject)
            {
                throw new JsThrow(realm.NewTypeError("registerProperty requires a descriptor object"));
            }

            var def = args[0].AsObject;

            var name = GetString(def, "name");
            var syntax = GetString(def, "syntax") ?? "*";
            var inheritsVal = def.Get("inherits");
            var initial = GetString(def, "initialValue");

            if (registered.Register(name, syntax, !inheritsVal.IsUndefined, initial) is { } error)
            {
                throw new JsThrow(realm.NewTypeError(error));
            }

            return JsValue.Undefined;
        }, length: 1);

        // CSSOM §6.5.1 — CSS.supports(property, value) and CSS.supports(conditionText).
        EventTargetBinding.DefineMethod(realm, css, "supports", (_, args) =>
        {
            if (args.Length == 0)
            {
                throw new JsThrow(realm.NewTypeError("CSS.supports requires an argument"));
            }

            var first = IdlMarshal.ToDomString(realm, args[0]);
            return JsValue.Boolean(args.Length >= 2 && !args[1].IsUndefined
                ? SupportsEvaluator.Supports(first, IdlMarshal.ToDomString(realm, args[1])) : SupportsEvaluator.Supports(first));
        }, length: 1);

        // WebIDL §3.7.3 — a namespace object has an @@toStringTag of its name,
        // making Object.prototype.toString.call(CSS) yield "[object CSS]".
        css.DefineOwnProperty(SymbolCtor.ToStringTag,
            PropertyDescriptor.Data(JsValue.String("CSS"), writable: false, enumerable: false, configurable: true));

        global.DefineOwnProperty("CSS",
            PropertyDescriptor.Data(JsValue.Object(css), writable: true, enumerable: false, configurable: true));
    }

    private static string? GetString(JsObject obj, string name)
    {
        var v = obj.Get(name);
        return v.IsNullish ? null : JsValue.ToStringValue(v);
    }
}
