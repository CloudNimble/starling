using Starling.Css.Cascade;
using Starling.Css.PropertiesValues;
using Starling.Css.Selectors;
using Starling.Css.TypedOm;
using Starling.Js.Intrinsics;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// The <c>window.CSS</c> namespace + <c>CSSStyleValue</c> global. Exposes the
/// Starling CSS Typed OM value model (CSS Typed OM 1) and the <c>@property</c>
/// registration API (CSS Properties and Values API 1) to scripts. Pure model
/// exposure: the numeric factories and <see cref="CssStyleValue.Parse"/> reuse
/// <c>Starling.Css.TypedOm</c>, and <c>registerProperty</c> applies the same
/// descriptor-validity rules as the <c>@property</c> at-rule parser.
/// </summary>
internal static class CssBinding
{
    public static void Install(JsRealm realm)
    {
        ArgumentNullException.ThrowIfNull(realm);
        var global = realm.GlobalObject;

        var css = new JsObject(realm.ObjectPrototype);

        // CSS Typed OM 1 §4.1 — numeric value factories. Each returns a
        // CSSUnitValue-shaped object {value, unit, toString()}.
        DefineUnitFactory(realm, css, "number", "number");
        DefineUnitFactory(realm, css, "px", "px");
        DefineUnitFactory(realm, css, "percent", "%");
        DefineUnitFactory(realm, css, "em", "em");
        DefineUnitFactory(realm, css, "rem", "rem");
        DefineUnitFactory(realm, css, "vw", "vw");
        DefineUnitFactory(realm, css, "vh", "vh");
        DefineUnitFactory(realm, css, "deg", "deg");
        DefineUnitFactory(realm, css, "s", "s");
        DefineUnitFactory(realm, css, "ms", "ms");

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

        // CSS Typed OM 1 §3.2 — CSSStyleValue.parse(property, cssText).
        var styleValue = new JsObject(realm.ObjectPrototype);
        EventTargetBinding.DefineMethod(realm, styleValue, "parse", (_, args) =>
        {
            var prop = args.Length > 0 ? IdlMarshal.ToDomString(realm, args[0]) : string.Empty;
            var text = args.Length > 1 ? IdlMarshal.ToDomString(realm, args[1]) : string.Empty;
            return JsValue.Object(BuildStyleValue(realm, CssStyleValue.Parse(prop, text)));
        }, length: 2);
        global.DefineOwnProperty("CSSStyleValue",
            PropertyDescriptor.Data(JsValue.Object(styleValue), writable: true, enumerable: false, configurable: true));
    }

    /// <summary>Wrap a declared CSS value (property + cssText) as a CSSStyleValue
    /// object, reusing <see cref="CssStyleValue.Parse"/>. Used by the Typed OM
    /// style maps (<c>attributeStyleMap</c> / <c>computedStyleMap</c>).</summary>
    internal static JsObject WrapDeclaredValue(JsRealm realm, string property, string cssText)
        => BuildStyleValue(realm, CssStyleValue.Parse(property, cssText));

    private static void DefineUnitFactory(JsRealm realm, JsObject css, string name, string unit)
        => EventTargetBinding.DefineMethod(realm, css, name, (_, args) =>
            JsValue.Object(BuildStyleValue(realm, new CssUnitValue(args.Length > 0 ? JsValue.ToNumber(args[0]) : 0, unit))), length: 1);

    private static JsObject BuildStyleValue(JsRealm realm, CssStyleValue value)
    {
        var o = new JsObject(realm.ObjectPrototype);
        if (value is CssUnitValue unit)
        {
            o.DefineOwnProperty("value", PropertyDescriptor.Data(JsValue.Number(unit.Value), writable: true, enumerable: true, configurable: true));
            o.DefineOwnProperty("unit", PropertyDescriptor.Data(JsValue.String(unit.Unit), writable: true, enumerable: true, configurable: true));
        }
        else if (value is CssKeywordValue keyword)
        {
            o.DefineOwnProperty("value", PropertyDescriptor.Data(JsValue.String(keyword.Value), writable: true, enumerable: true, configurable: true));
        }

        EventTargetBinding.DefineMethod(realm, o, "toString", (_, _) => JsValue.String(value.ToString()), length: 0);
        return o;
    }

    private static string? GetString(JsObject obj, string name)
    {
        var v = obj.Get(name);
        return v.IsNullish ? null : JsValue.ToStringValue(v);
    }
}
