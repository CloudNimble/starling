using Starling.Css.Cssom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// CSSOM host objects (CSSOM §6): <c>document.styleSheets</c> →
/// <c>StyleSheetList</c> → <c>CSSStyleSheet</c> → <c>cssRules</c> →
/// <c>CSSStyleRule</c> (<c>.selectorText</c>, <c>.style</c>, <c>.cssText</c>).
///
/// The model is backed by a live, mutable <see cref="CssomStyleSheet"/> per
/// <c>&lt;style&gt;</c>/<c>&lt;link&gt;</c>, cached per document so CSSOM edits
/// (setProperty / selectorText) round-trip. JS wrappers are thin and re-read the
/// host model on every access, so they can be rebuilt freely without losing state.
/// </summary>
internal static class CssomBinding
{
    /// <summary>HTMLStyleElement.sheet / HTMLLinkElement.sheet accessor body
    /// (CSSOM §6.5). Builds a live CSSStyleSheet from the element's current text
    /// content. The CSSOM sheet is cached and only re-parsed when the source text
    /// changes, so CSSOM mutations (selectorText / setProperty) round-trip while a
    /// test holds the same sheet, yet edits to the element's text are picked up.</summary>
    public static JsValue StyleElementSheetAccessor(JsRealm realm, JsValue thisV)
    {
        return DomWrappers.UnwrapElement(thisV)?.Sheet is { } sheet
            ? JsValue.Object(CssomBindings.BuildStyleSheet(realm, sheet)) : JsValue.Null;
    }

    /// <summary>document.styleSheets accessor body.</summary>
    public static JsValue StyleSheetsAccessor(JsRealm realm, JsValue thisV)
    {
        var doc = DomWrappers.UnwrapDocument(thisV);
        if (doc is null)
        {
            return JsValue.Null;
        }

        return JsValue.Object(CssomBindings.BuildStyleSheetList(realm, doc.StyleSheets));
    }

    public static JsObject BuildDeclaration(JsRealm realm, CssomDeclarationBlock block) => CssomBindings.BuildDeclaration(realm, block);
}

internal static partial class CssomBindings
{
    internal static JsObject BuildStyleSheetList(JsRealm realm, IReadOnlyList<CssomStyleSheet> sheets)
    {
        var obj = BuildList(realm, sheets.Count, i => JsValue.Object(BuildStyleSheet(realm, sheets[i])));
        InstallStyleSheetList(realm, obj, sheets);
        return obj;
    }

    private static partial JsValue StyleSheetListItem(JsRealm realm, IReadOnlyList<CssomStyleSheet> self, JsObject wrapper, int index) =>
        (uint)index < self.Count ? JsValue.Object(BuildStyleSheet(realm, self[index])) : JsValue.Null;

    internal static JsObject BuildStyleSheet(JsRealm realm, CssomStyleSheet sheet)
    {
        var obj = new JsObject(realm.ObjectPrototype);
        InstallCSSStyleSheet(realm, obj, sheet);
        return obj;
    }

    private static partial JsValue CSSStyleSheetRules(JsRealm realm, CssomStyleSheet self, JsObject wrapper) =>
        CSSStyleSheetCssRules(realm, self, wrapper);

    private static partial JsValue CSSStyleSheetCssRules(JsRealm realm, CssomStyleSheet self, JsObject wrapper)
    {
        var obj = BuildList(realm, self.Rules.Count, i => WrapRule(realm, self, i));
        InstallCSSRuleList(realm, obj, self);
        return JsValue.Object(obj);
    }

    private static partial JsValue CSSRuleListItem(JsRealm realm, CssomStyleSheet self, JsObject wrapper, int index) =>
        (uint)index < self.Rules.Count ? WrapRule(realm, self, index) : JsValue.Null;

    private static JsValue WrapRule(JsRealm realm, CssomStyleSheet sheet, int index) =>
        JsValue.Object(sheet.Rules[index] is { } rule
            ? BuildStyleRule(realm, rule) : BuildAtRulePlaceholder(realm, sheet.AtRuleTypeAt(index)));

    private static JsObject BuildList(JsRealm realm, int count, Func<int, JsValue> item)
    {
        var obj = new JsObject(realm.ObjectPrototype);
        for (var i = 0; i < count; i++)
        {
            obj.DefineOwnProperty(i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                PropertyDescriptor.Data(item(i), writable: false, enumerable: true, configurable: true));
        }
        obj.DefineOwnProperty("length",
            PropertyDescriptor.Data(JsValue.Number(count), writable: false, enumerable: false, configurable: true));
        return obj;
    }

    /// <summary>Build a minimal CSSRule-shaped object for an at-rule that the
    /// CSSOM model keeps as an opaque placeholder. Exposes a read-only
    /// <c>style</c> (an empty declaration) so @font-face rules can accept
    /// <c>setProperty("unicode-range", …)</c> calls from tests.</summary>
    private static JsObject BuildAtRulePlaceholder(JsRealm realm, int type)
    {
        var obj = new JsObject(realm.ObjectPrototype);
        var emptyBlock = new CssomDeclarationBlock();
        EventTargetBinding.DefineAccessor(realm, obj, "type", (_, _) => JsValue.Number(type));
        EventTargetBinding.DefineAccessor(realm, obj, "cssText", (_, _) => JsValue.String(""));
        EventTargetBinding.DefineAccessor(realm, obj, "style",
            (_, _) => JsValue.Object(BuildDeclaration(realm, emptyBlock)));
        return obj;
    }

    private static JsObject BuildStyleRule(JsRealm realm, CssomStyleRule rule)
    {
        var obj = new JsObject(realm.ObjectPrototype);
        InstallCSSStyleRule(realm, obj, rule);
        return obj;
    }

    private static partial JsValue CSSStyleRuleStyle(JsRealm realm, CssomStyleRule self, JsObject wrapper) =>
        JsValue.Object(BuildDeclaration(realm, self.Style));

    /// <summary>Build a CSSStyleDeclaration over a live declaration block.</summary>
    public static JsObject BuildDeclaration(JsRealm realm, CssomDeclarationBlock block)
    {
        var obj = new JsObject(realm.ObjectPrototype);

        InstallCSSStyleDeclaration(realm, obj, block);

        foreach (var kebab in NodeBindings.InlineStylePropertyNames)
        {
            var camel = NodeBindings.KebabToCamelPublic(kebab);
            JsValue Get(JsValue _, JsValue[] args) => JsValue.String(block.GetPropertyValue(kebab));
            JsValue Set(JsValue _, JsValue[] args)
            {
                block.SetProperty(kebab, args.Length > 0 ? JsValue.ToStringValue(args[0]) : "", null);
                return JsValue.Undefined;
            }

            EventTargetBinding.DefineAccessor(realm, obj, kebab, Get, Set);
            if (camel != kebab)
            {
                EventTargetBinding.DefineAccessor(realm, obj, camel, Get, Set);
            }
        }

        return obj;
    }
}
