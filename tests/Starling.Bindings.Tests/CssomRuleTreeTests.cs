// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The CSSOM rule tree as script sees it: rule interfaces, rule
/// lists, media lists and the style sheet list.</summary>
[TestClass]
public sealed class CssomRuleTreeTests
{
    private static JsRuntime BuildEnv(string styleCss)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var head = doc.CreateElement("head");
        var style = doc.CreateElement("style");
        style.AppendChild(doc.CreateTextNode(styleCss));
        doc.AppendChild(html);
        html.AppendChild(head);
        head.AppendChild(style);
        html.AppendChild(doc.CreateElement("body"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        return runtime;
    }

    private static string Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        new JsVm(runtime).Run(JsCompiler.Compile(program));
        return runtime.GetGlobal("result").AsString;
    }

    private const string Err = "function err(f) { try { f(); return 'ok'; } catch (e) { return e.name; } }";

    [Spec("cssom", "https://drafts.csswg.org/cssom/#the-cssrule-interface", section: "6.4.2")]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#interface-prototype-object", section: "3.7.3")]
    [SpecFact]
    public void Rule_interfaces_form_the_IDL_prototype_chain_and_cannot_be_constructed()
    {
        var rt = BuildEnv("");
        Eval(rt, Err + """
            var chain = [
              Object.getPrototypeOf(CSSStyleRule.prototype) === CSSGroupingRule.prototype,
              Object.getPrototypeOf(CSSMediaRule.prototype) === CSSConditionRule.prototype,
              Object.getPrototypeOf(CSSConditionRule.prototype) === CSSGroupingRule.prototype,
              Object.getPrototypeOf(CSSGroupingRule.prototype) === CSSRule.prototype,
              Object.getPrototypeOf(CSSKeyframesRule.prototype) === CSSRule.prototype,
              Object.getPrototypeOf(CSSFontFaceDescriptors.prototype) === CSSStyleDeclaration.prototype,
              Object.getPrototypeOf(CSSStyleSheet.prototype) === StyleSheet.prototype];
            result = [chain.join(','), err(function () { new CSSRule(); }), err(function () { CSSStyleRule(); }),
              err(function () { new MediaList(); }), err(function () { new CSSRuleList(); }),
              CSSRule.STYLE_RULE, CSSRule.MEDIA_RULE, CSSRule.KEYFRAMES_RULE, CSSRule.SUPPORTS_RULE, CSSRule.prototype.NAMESPACE_RULE,
              Object.prototype.toString.call(CSSMediaRule.prototype)].join('|');
            """).Should().Be("true,true,true,true,true,true,true|TypeError|TypeError|TypeError|TypeError|1|4|7|12|10|[object CSSMediaRule]");
    }

    private const string AllRules = """
        @import url("theme.css") layer(base) supports(display: grid) screen;
        @namespace svg url(http://www.w3.org/2000/svg);
        @layer reset, base.core;
        p { color: red; }
        @media screen and (min-width:480px) { p { color: blue; } }
        @supports (display: grid) { p { display: grid; } }
        @container card (min-width: 400px) { p { margin: 0px; } }
        @layer base { p { top: 0px; } }
        @starting-style { p { opacity: 0; } }
        @keyframes spin { from { top: 0px; } 50%, to { top: 10px; } }
        @font-face { font-family: Foo; src: url(foo.woff); }
        @property --size { syntax: "<length>"; inherits: false; initial-value: 0px; }
        @counter-style thumbs { system: cyclic; symbols: "x" y; suffix: " "; }
        @page :first { margin: 1in; @top-left { margin-left: 2px; } }
        @font-feature-values Foo { @swash { fancy: 1; } }
        @unknown-rule;
        """;

    [Spec("cssom", "https://drafts.csswg.org/cssom/#css-rules", section: "6.4")]
    [SpecFact]
    public void Each_parsed_at_rule_has_its_interface_and_type_and_unexposed_rules_are_skipped()
    {
        var rt = BuildEnv(AllRules);
        Eval(rt, """
            var rules = document.styleSheets[0].cssRules;
            var out = [];
            for (var i = 0; i < rules.length; i++) {
              out.push(Object.prototype.toString.call(rules[i]).slice(8, -1) + ':' + rules[i].type);
            }
            result = rules.length + ' ' + out.join(' ');
            """).Should().Be("14 CSSImportRule:3 CSSNamespaceRule:10 CSSLayerStatementRule:0 CSSStyleRule:1 CSSMediaRule:4 "
            + "CSSSupportsRule:12 CSSContainerRule:0 CSSLayerBlockRule:0 CSSStartingStyleRule:0 CSSKeyframesRule:7 "
            + "CSSFontFaceRule:5 CSSPropertyRule:0 CSSCounterStyleRule:11 CSSPageRule:6");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#serialize-a-css-rule", section: "6.4.2")]
    [SpecFact]
    public void CssText_serializes_each_rule_kind()
    {
        var rt = BuildEnv(AllRules);
        Eval(rt, """
            var rules = document.styleSheets[0].cssRules, out = [];
            for (var i = 0; i < rules.length; i++) { out.push(rules[i].cssText); }
            rules[0].cssText = 'p {}';
            out.push(rules[0].cssText === out[0]);
            result = out.join('\n#\n');
            """).Should().Be(string.Join("\n#\n",
            "@import url(\"theme.css\") layer(base) supports(display: grid) screen;",
            "@namespace svg url(\"http://www.w3.org/2000/svg\");",
            "@layer reset, base.core;",
            "p { color: red; }",
            "@media screen and (min-width: 480px) {\n  p { color: blue; }\n}",
            "@supports (display: grid) {\n  p { display: grid; }\n}",
            "@container card (min-width: 400px) {\n  p { margin: 0px; }\n}",
            "@layer base {\n  p { top: 0px; }\n}",
            "@starting-style {\n  p { opacity: 0; }\n}",
            "@keyframes spin {\n  0% { top: 0px; }\n  50%, 100% { top: 10px; }\n}",
            "@font-face { font-family: Foo; src: url(\"foo.woff\"); }",
            "@property --size { syntax: \"<length>\"; inherits: false; initial-value: 0px; }",
            "@counter-style thumbs { system: cyclic; symbols: \"x\" y; suffix: \" \"; }",
            "@page :first { margin: 1in; @top-left { margin-left: 2px; } }",
            "true"));
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#the-cssimportrule-interface", section: "6.4.5")]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#the-cssnamespacerule-interface", section: "6.4.8")]
    [Spec("css-cascade-5", "https://drafts.csswg.org/css-cascade-5/#the-csslayerstatementrule-interface", section: "7.2")]
    [SpecFact]
    public void Statement_rules_expose_their_parts()
    {
        var rt = BuildEnv(AllRules);
        Eval(rt, """
            var rules = document.styleSheets[0].cssRules;
            var imp = rules[0], ns = rules[1], layers = rules[2];
            var names = layers.nameList;
            names.push = null;
            result = [imp.href, imp.media.mediaText, imp.layerName, imp.supportsText, String(imp.styleSheet),
              ns.prefix, ns.namespaceURI, names.join('/'), Object.isFrozen(names), layers.nameList === names,
              rules[7].name, rules[6].containerName, rules[6].containerQuery, rules[6].conditionText,
              rules[5].conditionText, rules[5].matches, rules[4].conditionText].join('|');
            """).Should().Be("theme.css|screen|base|display: grid|null|svg|http://www.w3.org/2000/svg|reset/base.core|true|true"
            + "|base|card|(min-width: 400px)|card (min-width: 400px)|(display: grid)|true|screen and (min-width: 480px)");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssrulelist-item", section: "6.3")]
    [SpecFact]
    public void Rule_wrappers_keep_their_identity_across_inserts_and_deletes()
    {
        var rt = BuildEnv("a { color: red; } @media print { b { color: red; } }");
        Eval(rt, """
            var sheet = document.styleSheets[0], rules = sheet.cssRules, a = rules[0], media = rules[1];
            var same = [rules === sheet.cssRules, sheet.rules === rules, rules[0] === rules.item(0), a.style === a.style,
              media.media === media.media, media.cssRules === media.cssRules, document.styleSheets === document.styleSheets];
            sheet.insertRule('c { color: red; }', 0);
            media.insertRule('d { color: red; }', 0);
            same.push(rules[1] === a, rules[2] === media, media.cssRules[1].selectorText);
            sheet.deleteRule(0);
            same.push(rules[0] === a, rules.length);
            result = same.join(',');
            """).Should().Be("true,true,true,true,true,true,true,true,true,b,true,2");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssrule-parentrule", section: "6.4.2")]
    [SpecFact]
    public void Parent_rule_and_sheet_follow_the_tree_and_clear_on_removal()
    {
        var rt = BuildEnv("@media print { a { color: red; } } b { color: red; }");
        Eval(rt, """
            var sheet = document.styleSheets[0], media = sheet.cssRules[0], a = media.cssRules[0], b = sheet.cssRules[1];
            var out = [String(media.parentRule), media.parentStyleSheet === sheet, a.parentRule === media, a.parentStyleSheet === sheet,
              a.style.parentRule === a];
            media.deleteRule(0);
            sheet.deleteRule(1);
            out.push(String(a.parentRule), String(a.parentStyleSheet), String(b.parentStyleSheet), b.cssText);
            result = out.join(',');
            """).Should().Be("null,true,true,true,true,null,null,null,b { color: red; }");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#the-medialist-interface", section: "4.2")]
    [SpecFact]
    public void MediaList_reads_and_edits_its_queries()
    {
        var rt = BuildEnv("@media SCREEN and (Min-Width:480px), print, all and (color) { }");
        Eval(rt, Err + """
            var rule = document.styleSheets[0].cssRules[0], media = rule.media, out = [];
            out.push(media.length, media.mediaText, String(media), media[0], media.item(1), String(media[3]), String(media.item(3)));
            media.deleteMedium('print');
            media.appendMedium('speech');
            media.appendMedium('speech');
            out.push(media.mediaText, err(function () { media.deleteMedium('tv'); }));
            media.mediaText = null;
            out.push(JSON.stringify(media.mediaText), media.length);
            rule.media = 'print';
            out.push(rule.media === media, media.mediaText, rule.conditionText, Object.keys(media).join(''));
            result = out.join('|');
            """).Should().Be("3|screen and (min-width: 480px), print, (color)|screen and (min-width: 480px), print, (color)"
            + "|screen and (min-width: 480px)|print|undefined|null"
            + "|screen and (min-width: 480px), (color), speech|NotFoundError|\"\"|0|true|print|print|0");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-stylesheet-media", section: "6.1.1")]
    [SpecFact]
    public void Sheet_media_starts_from_the_constructor_option_and_forwards_assignment()
    {
        var rt = BuildEnv("");
        Eval(rt, """
            var sheet = new CSSStyleSheet({ media: 'screen, print' });
            var copy = new CSSStyleSheet({ media: sheet.media });
            var media = sheet.media;
            sheet.media = 'tv';
            result = [copy.media.mediaText, media === sheet.media, sheet.media.mediaText, document.styleSheets[0].media.length,
              String(sheet.parentStyleSheet), String(sheet.ownerRule)].join('|');
            """).Should().Be("screen, print|true|tv|0|null|null");
    }

    [Spec("css-animations-1", "https://drafts.csswg.org/css-animations-1/#interface-csskeyframesrule", section: "6.2")]
    [Spec("css-animations-1", "https://drafts.csswg.org/css-animations-1/#interface-csskeyframerule", section: "6.1")]
    [SpecFact]
    public void Keyframes_rule_appends_finds_and_deletes_keyframes()
    {
        var rt = BuildEnv("@keyframes foo { 0% { top: 0px; } 100% { top: 200px; } }");
        Eval(rt, Err + """
            var k = document.styleSheets[0].cssRules[0], out = [];
            k.appendRule('50% { top: 100px; }');
            k.appendRule('0% { top: 50px; }');
            k.appendRule('nonsense');
            out.push(k.length, k[2].cssText, String(k[4]), k.findRule('0%').cssText, k.findRule('from') === k[3], String(k.findRule('70%')));
            k.deleteRule('100%');
            k.deleteRule('80%');
            out.push(k.cssRules.length, k[1].keyText, k[0].parentRule === k);
            k[0].keyText = 'from, 25%';
            out.push(k[0].keyText, err(function () { k[0].keyText = 'sideways'; }), k[0].keyText);
            k.name = 'none';
            out.push(k.name, k.cssText.split('\n')[0]);
            k.name = 'bar';
            out.push(k.cssText.split('\n')[0], k[0].style.top);
            k[0].style = 'top: 1px';
            out.push(k[0].style.top);
            result = out.join('|');
            """).Should().Be("4|50% { top: 100px; }|undefined|0% { top: 50px; }|true|null|3|50%|true|0%, 25%|SyntaxError|0%, 25%"
            + "|none|@keyframes \"none\" {|@keyframes bar {|0px|1px");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#insert-a-css-rule", section: "6.3")]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#remove-a-css-rule", section: "6.3")]
    [SpecFact]
    public void InsertRule_and_deleteRule_enforce_rule_order()
    {
        var rt = BuildEnv("@import url(a.css); @namespace url(x); p { color: red; }");
        Eval(rt, Err + """
            var sheet = document.styleSheets[0];
            result = [
              err(function () { sheet.insertRule('@import url(b.css);', 3); }),
              err(function () { sheet.insertRule('p {}', 0); }),
              err(function () { sheet.insertRule('@namespace url(y);', 2); }),
              err(function () { sheet.insertRule('@unknown-rule { margin: 0 }', 3); }),
              err(function () { sheet.insertRule('p {}', 4); }),
              err(function () { sheet.deleteRule(1); }),
              sheet.insertRule('@import url(b.css);', 1),
              sheet.cssRules[1].href,
              err(function () { sheet.cssRules[3].insertRule('x {}'); })].join('|');
            """).Should().Be("HierarchyRequestError|HierarchyRequestError|InvalidStateError|SyntaxError|IndexSizeError|InvalidStateError|1|b.css|ok");
    }

    [Spec("css-nesting-1", "https://drafts.csswg.org/css-nesting-1/#cssom", section: "5")]
    [SpecFact]
    public void Style_rules_hold_nested_rules_and_nested_declarations()
    {
        var rt = BuildEnv(".a { color: red; &.b { color: blue; } top: 1px; > .c { color: green; } @media screen { left: 2px; } }");
        Eval(rt, Err + """
            var a = document.styleSheets[0].cssRules[0], rules = a.cssRules, out = [];
            for (var i = 0; i < rules.length; i++) { out.push(rules[i].constructor.name + ':' + (rules[i].selectorText || rules[i].cssText)); }
            out.push(rules[3].cssRules[0].constructor.name, rules[1].parentRule === a);
            out.push(a.insertRule('bottom: 3px', 0), rules[0].constructor.name, rules[0].style.bottom);
            out.push(a.insertRule('& .d { color: red; }', 0), rules[0].selectorText);
            out.push(err(function () { a.insertRule('@font-face { font-family: x }'); }), err(function () { a.insertRule('p {} q {}'); }));
            rules[2].selectorText = '&:hover';
            out.push(rules[2].selectorText);
            result = out.join('|') + '\n' + a.cssText;
            """).Should().Be("CSSStyleRule:&.b|CSSNestedDeclarations:top: 1px;|CSSStyleRule:> .c|CSSMediaRule:@media screen {\n  left: 2px;\n}"
            + "|CSSNestedDeclarations|true|0|CSSNestedDeclarations|3px|0|& .d|SyntaxError|SyntaxError|&:hover\n"
            + ".a {\n  color: red;\n  & .d { color: red; }\n  bottom: 3px;\n  &:hover { color: blue; }\n  top: 1px;\n"
            + "  > .c { color: green; }\n  @media screen {\n  left: 2px;\n}\n}");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstylerule-style", section: "6.4.3")]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#PutForwards", section: "3.3.13")]
    [SpecFact]
    public void Style_assignment_forwards_to_cssText()
    {
        var rt = BuildEnv("p { color: red; } @font-face { font-family: Foo; }");
        Eval(rt, """
            var rules = document.styleSheets[0].cssRules, p = rules[0], face = rules[1], style = p.style;
            p.style = 'color: blue; top: 1px';
            face.style.fontDisplay = 'swap';
            result = [p.style === style, p.cssText, face.style instanceof CSSFontFaceDescriptors, face.style.fontFamily,
              face.style['font-display'], face.cssText, face.style.parentRule === face].join('|');
            """).Should().Be("true|p { color: blue; top: 1px; }|true|Foo|swap|@font-face { font-family: Foo; font-display: swap; }|true");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#the-stylesheetlist-interface", section: "6.2.1")]
    [SpecFact]
    public void StyleSheetList_is_live_and_the_same_object()
    {
        var rt = BuildEnv("p {}");
        Eval(rt, """
            var list = document.styleSheets, before = list.length;
            var style = document.createElement('style');
            style.textContent = 'q {}';
            document.head.appendChild(style);
            result = [before, list.length, list[1] === style.sheet, list.item(1) === style.sheet, String(list[2]), String(list.item(2)),
              list instanceof StyleSheetList].join('|');
            """).Should().Be("1|2|true|true|undefined|null|true");
    }

    [Spec("css-properties-values-api-1", "https://drafts.css-houdini.org/css-properties-values-api-1/#the-css-property-rule-interface", section: "4.1")]
    [SpecFact]
    public void Property_rule_exposes_its_descriptors()
    {
        var rt = BuildEnv("@property --any { syntax: '*'; inherits: true; } @property --bad { inherits: true; }");
        Eval(rt, """
            var rules = document.styleSheets[0].cssRules, r = rules[0];
            result = [rules.length, r.name, r.syntax, r.inherits, String(r.initialValue)].join('|');
            """).Should().Be("1|--any|*|true|null");
    }

    [Spec("css-counter-styles-3", "https://drafts.csswg.org/css-counter-styles-3/#the-csscounterstylerule-interface", section: "9")]
    [SpecFact]
    public void Counter_style_rule_sets_only_valid_descriptor_values()
    {
        var rt = BuildEnv("@counter-style thumbs { system: cyclic; symbols: a b; } @counter-style none { system: cyclic; }");
        Eval(rt, """
            var rules = document.styleSheets[0].cssRules, r = rules[0], out = [rules.length];
            r.name = 'stars';
            r.name = 'none';
            r.suffix = '") "';
            r.prefix = 'a b';
            r.range = '1 10, 20 infinite';
            r.range = '10 1';
            r.pad = '3 "0"';
            r.system = 'numeric';
            r.system = 'cyclic';
            r.additiveSymbols = '1 a, b 2';
            out.push(r.name, r.suffix, r.prefix, r.range, r.pad, r.system, r.additiveSymbols, r.negative, r.cssText);
            result = out.join('|');
            """).Should().Be("1|stars|\") \"||1 10, 20 infinite|3 \"0\"|cyclic|1 a, b 2||"
            + "@counter-style stars { system: cyclic; symbols: a b; suffix: \") \"; range: 1 10, 20 infinite; pad: 3 \"0\"; additive-symbols: 1 a, b 2; }");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#the-csspagerule-interface", section: "6.4.6")]
    [SpecFact]
    public void Page_rule_reads_and_sets_its_selector_and_descriptors()
    {
        var rt = BuildEnv("@page { margin-top: 1in; }");
        Eval(rt, Err + """
            var r = document.styleSheets[0].cssRules[0], out = [r.selectorText, r.style instanceof CSSPageDescriptors, r.style.marginTop];
            r.selectorText = 'named:First';
            out.push(r.selectorText);
            r.selectorText = 'named :first';
            r.selectorText = ':middle';
            out.push(r.selectorText);
            r.style.size = 'A4';
            r.style['page-orientation'] = 'rotate-left';
            out.push(r.cssText, r.cssRules.length, err(function () { r.insertRule('p { color: red; }'); }));
            result = out.join('|');
            """).Should().Be("|true|1in|named:first|named:first|@page named:first { margin-top: 1in; size: A4; page-orientation: rotate-left; }|0|HierarchyRequestError");
    }

    [Spec("dom", "https://dom.spec.whatwg.org/#dom-element-classlist", section: "4.9")]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#PutForwards", section: "3.3.13")]
    [SpecFact]
    public void ClassList_assignment_forwards_to_its_value()
    {
        var rt = BuildEnv("");
        Eval(rt, """
            var el = document.body, list = el.classList;
            el.classList = 'a b';
            result = [el.className, el.classList === list, list.length].join('|');
            """).Should().Be("a b|true|2");
    }
}
