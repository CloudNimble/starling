using Starling.Css.Cssom;
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// CSSOM host objects (CSSOM §6): <c>document.styleSheets</c>, the sheets of
/// <c>&lt;style&gt;</c> and <c>&lt;link&gt;</c> elements, and constructed
/// sheets. The live model is in <c>Starling.Css.Cssom</c>; each model object
/// has one wrapper per realm.
/// </summary>
internal static class CssomBinding
{
    /// <summary>HTMLStyleElement.sheet / HTMLLinkElement.sheet accessor body
    /// (CSSOM §6.5). The sheet is cached per element and only re-parsed when
    /// the source text changes, so CSSOM edits round-trip.</summary>
    public static JsValue StyleElementSheetAccessor(JsRealm realm, JsValue thisV)
    {
        return DomWrappers.UnwrapElement(thisV)?.Sheet is { } sheet
            ? JsValue.Object(CssomBindings.BuildStyleSheet(realm, sheet)) : JsValue.Null;
    }

    /// <summary>HTML §4.2.6 style <c>disabled</c> getter: false without an
    /// associated sheet, otherwise the sheet's disabled flag.</summary>
    public static JsValue GetStyleElementDisabled(Element style) =>
        JsValue.Boolean(style.IsConnected && style.Sheet is { Disabled: true });

    /// <summary>HTML §4.2.6 style <c>disabled</c> setter: sets the associated
    /// sheet's disabled flag, which restyles; does nothing without a sheet.</summary>
    public static void SetStyleElementDisabled(Element style, JsValue value)
    {
        var disabled = JsValue.ToBoolean(value);
        if (style.IsConnected && style.Sheet is { } sheet)
        {
            sheet.Disabled = disabled;
        }
    }

    /// <summary>document.styleSheets accessor body.</summary>
    public static JsValue StyleSheetsAccessor(JsRealm realm, JsValue thisV)
    {
        var doc = DomWrappers.UnwrapDocument(thisV);
        if (doc is null)
        {
            return JsValue.Null;
        }

        CssomBindings.InstallWithStyleAttributes(realm);
        return IdlInterfaces.Wrap(realm, CssomStyleSheetList.For(doc));
    }

    public static JsObject BuildDeclaration(JsRealm realm, CssStyleDeclaration declaration) => CssomBindings.BuildDeclaration(realm, declaration);
}

internal static partial class CssomBindings
{
    // CSS Conditional 3 §7.2: an empty media list matches every environment.
    // The other lists evaluate like window.matchMedia against the realm's layout.
    private static partial JsValue CSSMediaRuleMatches(JsRealm realm, CssomMediaRule self, JsObject wrapper) =>
        JsValue.Boolean(self.Media.MediaText.Length == 0 || WindowBinding.LayoutHostForRealm(realm)?.MatchMedia(self.Media.MediaText) == true);

    internal static JsObject BuildStyleSheet(JsRealm realm, CssomStyleSheet sheet)
    {
        InstallWithStyleAttributes(realm);
        return IdlInterfaces.Wrap(realm, sheet).AsObject;
    }

    // CSSOM §6.1.2 constructor steps: baseURL parses against the document's
    // base URL, and a sheet without one resolves against the document's.
    private static partial Func<CssomStyleSheet> ConstructCSSStyleSheet(JsRealm realm, JsValue[] args)
    {
        var options = IdlMarshal.ToDictionary(realm, IdlMarshal.Argument(args, 0), "CSSStyleSheetInit");
        var document = WindowBinding.AssociatedDocument(realm);
        Starling.Url.Url? sheetBase = null;
        if (IdlMarshal.DictionaryMember(realm, options, "baseURL") is { IsNullish: false } baseUrl)
        {
            var text = IdlMarshal.ToDomString(realm, baseUrl);
            sheetBase = Starling.Url.UrlParser.Parse(text, document.BaseUrl) is { IsOk: true } parsed
                ? parsed.Value
                : throw DomExceptionBinding.Throw(realm, "NotAllowedError", $"'{text}' is not a valid base URL.");
        }

        var disabled = JsValue.ToBoolean(IdlMarshal.DictionaryMember(realm, options, "disabled"));
        var media = IdlMarshal.DictionaryMember(realm, options, "media") switch
        {
            { IsUndefined: true } => string.Empty,
            var value when IdlInterfaces.Unwrap<CssomMediaList>(value) is { } list => list.MediaText,
            var value => IdlMarshal.ToDomString(realm, value),
        };
        return () => CssomStyleSheet.Construct(document, media, disabled, sheetBase);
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
        self.InsertRule(rule, index ?? self.CssRules.Length);
        return JsValue.Number(-1);
    }

    // FrozenArray<CSSOMString>: one frozen array per rule, since the names never change.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsObject, JsObject> NameLists = new();

    private static partial JsValue CSSLayerStatementRuleNameList(JsRealm realm, CssomLayerStatementRule self, JsObject wrapper) =>
        JsValue.Object(NameLists.GetValue(wrapper, _ =>
            IdlMarshal.FrozenArray(realm, [.. self.NameList.Select(name => JsValue.String(name))]).AsObject));

    /// <summary>The CSSStyleProperties wrapper of <paramref name="declaration"/>.</summary>
    public static JsObject BuildDeclaration(JsRealm realm, CssStyleDeclaration declaration)
    {
        InstallWithStyleAttributes(realm);
        return IdlInterfaces.Wrap(realm, declaration).AsObject;
    }

    /// <summary>Installs the group and, on CSSStyleProperties.prototype, the
    /// camel-cased, webkit-cased and dashed attribute of each supported
    /// property (CSSOM §6.7.1).</summary>
    internal static void InstallWithStyleAttributes(JsRealm realm)
    {
        InstallDeferringStyleAttributes(realm);
        IdlInterfaces.RunDeferredMembers(realm, "CSSStyleProperties");
    }

    /// <summary>Installs the group. The style attributes, an accessor per name of each property, install when script first
    /// reaches CSSStyleProperties.prototype, so a window whose script never does skips them.</summary>
    internal static void InstallDeferringStyleAttributes(JsRealm realm)
    {
        Install(realm);

        // CSSStyleRule.styleMap returns a StylePropertyMap of the Typed OM group.
        TypedOmBindings.Install(realm);
        if (IdlInterfaces.TryBeginGroup(realm, "CssomStyleAttributes"))
        {
            IdlInterfaces.DeferMembers(realm, "CSSStyleProperties", () => InstallStyleAttributes(realm));
        }
    }

    private static void InstallStyleAttributes(JsRealm realm)
    {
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
