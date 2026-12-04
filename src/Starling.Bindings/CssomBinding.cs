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

    public static JsObject BuildDeclaration(JsRealm realm, CssStyleDeclaration declaration) => CssomBindings.BuildDeclaration(realm, declaration);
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
        InstallWithStyleAttributes(realm);
        return IdlInterfaces.Wrap(realm, sheet).AsObject;
    }

    // CSSOM §6.1.2 constructor steps. Only `disabled` of CSSStyleSheetInit has
    // an effect; baseURL and media are converted and ignored.
    private static partial Func<CssomStyleSheet> ConstructCSSStyleSheet(JsRealm realm, JsValue[] args)
    {
        var options = IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 0), "CSSStyleSheetInit");
        if (IdlMarshal.DictionaryMember(realm, options, "baseURL") is { IsNullish: false } baseUrl)
        {
            IdlMarshal.ToDomString(realm, baseUrl);
        }

        var disabled = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, options, "disabled"));
        if (IdlMarshal.DictionaryMember(realm, options, "media") is { IsUndefined: false, IsObject: false } media)
        {
            IdlMarshal.ToDomString(realm, media);
        }

        var document = WindowBinding.AssociatedDocument(realm);
        return () => CssomStyleSheet.Construct(document, disabled);
    }

    private static partial JsValue StyleSheetOwnerNode(JsRealm realm, IStyleSheet self, JsObject wrapper) =>
        self is CssomStyleSheet { OwnerNode: { } owner } ? JsValue.Object(DomWrappers.Wrap(realm, owner)) : JsValue.Null;

    // CSSOM §6.1.2 replace: the rules are parsed synchronously here, so the
    // promise settles with the sheet or with the NotAllowedError.
    private static partial JsValue CSSStyleSheetReplace(JsRealm realm, CssomStyleSheet self, JsObject wrapper, string text)
    {
        try
        {
            self.ReplaceSync(text);
            return FetchBinding.ResolvedPromise(realm, JsValue.Object(wrapper));
        }
        catch (Starling.Dom.DomException ex)
        {
            return FetchBinding.RejectedPromise(realm, DomExceptionBinding.Make(realm, ex.Name, ex.Message));
        }
    }

    // CSSOM §6.1.3 addRule: inserts "selector { style }" and returns -1.
    private static partial JsValue CSSStyleSheetAddRule(JsRealm realm, CssomStyleSheet self, JsObject wrapper, string selector, string style, int? index)
    {
        var rule = style.Length == 0 ? $"{selector} {{ }}" : $"{selector} {{ {style} }}";
        self.InsertRule(rule, index ?? self.Rules.Count);
        return JsValue.Number(-1);
    }

    private static partial JsValue CSSStyleSheetRules(JsRealm realm, CssomStyleSheet self, JsObject wrapper) =>
        CSSStyleSheetCssRules(realm, self, wrapper);

    private static partial JsValue CSSStyleSheetCssRules(JsRealm realm, CssomStyleSheet self, JsObject wrapper) =>
        BuildRuleList(realm, self.CssRules);

    private static partial JsValue CSSMediaRuleCssRules(JsRealm realm, CssomGroupingRule self, JsObject wrapper) =>
        BuildRuleList(realm, self.CssRules);

    private static partial JsValue CSSSupportsRuleCssRules(JsRealm realm, CssomGroupingRule self, JsObject wrapper) =>
        BuildRuleList(realm, self.CssRules);

    private static JsValue BuildRuleList(JsRealm realm, CssomRuleList rules)
    {
        var obj = BuildList(realm, rules.Count, i => WrapRule(realm, rules, i));
        InstallCSSRuleList(realm, obj, rules);
        return JsValue.Object(obj);
    }

    private static partial JsValue CSSRuleListItem(JsRealm realm, CssomRuleList self, JsObject wrapper, int index) =>
        (uint)index < self.Count ? WrapRule(realm, self, index) : JsValue.Null;

    private static JsValue WrapRule(JsRealm realm, CssomRuleList rules, int index)
    {
        if (rules.StyleRules[index] is { } style)
        {
            return JsValue.Object(BuildStyleRule(realm, style));
        }

        if (rules.GroupingRuleAt(index) is { } group)
        {
            var obj = new JsObject(realm.ObjectPrototype);
            if (group.Type == 4)
            {
                InstallCSSMediaRule(realm, obj, group);
            }
            else
            {
                InstallCSSSupportsRule(realm, obj, group);
            }

            return JsValue.Object(obj);
        }

        return JsValue.Object(BuildAtRulePlaceholder(realm, rules.TypeAt(index)));
    }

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
        IdlInterfaces.ArrayValuesIterator(realm, obj);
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

    /// <summary>The CSSStyleProperties wrapper of <paramref name="declaration"/>.</summary>
    public static JsObject BuildDeclaration(JsRealm realm, CssStyleDeclaration declaration)
    {
        InstallWithStyleAttributes(realm);
        return IdlInterfaces.Wrap(realm, declaration).AsObject;
    }

    private static partial JsValue CSSStyleDeclarationParentRule(JsRealm realm, CssStyleDeclaration self, JsObject wrapper) =>
        self.ParentRule is { } rule ? JsValue.Object(BuildStyleRule(realm, rule)) : JsValue.Null;

    /// <summary>Installs the group and, on CSSStyleProperties.prototype, the
    /// camel-cased, webkit-cased and dashed attribute of each supported
    /// property (CSSOM §6.7.1).</summary>
    internal static void InstallWithStyleAttributes(JsRealm realm)
    {
        Install(realm);
        if (!IdlInterfaces.TryBeginGroup(realm, "CssomStyleAttributes"))
        {
            return;
        }

        var prototype = IdlInterfaces.ExistingPrototype(realm, "CSSStyleProperties");
        foreach (var (attribute, property) in CssStyleProperties.Attributes)
        {
            IdlInterfaces.Accessor(realm, prototype, attribute,
                thisValue => IdlMarshal.WrapString(IdlMarshal.Receiver<CssStyleProperties>(realm, thisValue, "CSSStyleProperties", attribute).GetPropertyValue(property)),
                (thisValue, value) => IdlMarshal.Receiver<CssStyleProperties>(realm, thisValue, "CSSStyleProperties", attribute)
                    .SetProperty(property, value.IsNull ? string.Empty : IdlMarshal.ToDomString(realm, value), string.Empty));
        }
    }
}

internal static partial class CssomBindings
{
    private static partial JsValue GetDocumentAdoptedStyleSheets(JsRealm realm, Starling.Dom.Document self, JsObject wrapper) =>
        AdoptedStyleSheetsBinding.Get(realm, self, wrapper);

    private static partial void SetDocumentAdoptedStyleSheets(JsRealm realm, Starling.Dom.Document self, JsObject wrapper, JsValue value) =>
        AdoptedStyleSheetsBinding.Set(realm, self, wrapper, value);

    private static partial JsValue GetShadowRootAdoptedStyleSheets(JsRealm realm, Starling.Dom.ShadowRoot self, JsObject wrapper) =>
        AdoptedStyleSheetsBinding.Get(realm, self, wrapper);

    private static partial void SetShadowRootAdoptedStyleSheets(JsRealm realm, Starling.Dom.ShadowRoot self, JsObject wrapper, JsValue value) =>
        AdoptedStyleSheetsBinding.Set(realm, self, wrapper, value);
}
