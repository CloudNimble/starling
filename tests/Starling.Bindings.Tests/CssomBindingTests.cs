using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// CSSOM stylesheet subsystem (CSSOM §6): document.styleSheets →
/// CSSStyleSheet.cssRules → CSSStyleRule (.style / .selectorText / .cssText).
/// Mirrors the chain exercised by css/css-syntax WPT tests.
/// </summary>
[TestClass]
public sealed class CssomBindingTests
{
    private static (JsRuntime, Document) BuildEnv(string styleCss)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var head = doc.CreateElement("head");
        var style = doc.CreateElement("style");
        style.AppendChild(doc.CreateTextNode(styleCss));
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(head);
        head.AppendChild(style);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        return (runtime, doc);
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#js-iterable", "3.7.9")]
    public void StyleSheetList_and_CSSRuleList_iterate_with_the_array_values_iterator()
    {
        var (rt, _) = BuildEnv(".first { color: blue; } @media screen { p { top: 0 } } .second { color: red; }");
        Eval(rt, """
            var sheets = document.styleSheets, rules = sheets[0].cssRules;
            var selectors = [];
            for (var rule of rules) { selectors.push(String(rule.selectorText)); }
            result = [
                [...sheets].length, [...sheets][0] === sheets[0],
                selectors.join('/'),
                Array.from(rules).length,
                sheets[Symbol.iterator] === Array.prototype.values,
                rules[Symbol.iterator] === Array.prototype.values,
                Object.keys(rules).join(''), rules.length, sheets.length,
                rules.item(2).selectorText, rules[2].selectorText, sheets.item(0) === sheets[0], sheets.item(1)
            ].join('|');
        """).AsString.Should().Be("1|true|.first/undefined/.second|3|true|true|012|3|1|.second|.second|true|");
    }

    [TestMethod]
    public void StyleSheets_exposes_inline_style_element()
    {
        var (rt, _) = BuildEnv(".foo { color: red; }");
        Eval(rt, "result = document.styleSheets.length;").AsNumber.Should().Be(1);
        Eval(rt, "result = document.styleSheets[0].cssRules.length;").AsNumber.Should().Be(1);
    }

    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-unsigned-long", section: "3.2.12")]
    [SpecFact]
    public void List_item_converts_an_unsigned_index_before_reading_the_sheet()
    {
        var (rt, _) = BuildEnv(".first { color: blue; } .second { color: red; }");
        Eval(rt, "result = document.styleSheets.item(4294967296)?.cssRules.item(4294967297)?.selectorText;")
            .Should().Be(JsValue.String(".second"));
    }

    [TestMethod]
    public void CssRules_exposes_style_rule_selector_and_style()
    {
        var (rt, _) = BuildEnv(".foo { color: red; }");
        Eval(rt, "result = document.styleSheets[0].cssRules[0].selectorText;")
            .AsString.Should().Be(".foo");
        Eval(rt, "result = document.styleSheets[0].cssRules[0].style.getPropertyValue('color');")
            .AsString.Should().Be("red");
    }

    [TestMethod]
    public void SetProperty_round_trips_via_getPropertyValue()
    {
        var (rt, _) = BuildEnv(".foo {}");
        Eval(rt, """
            var s = document.styleSheets[0].cssRules[0].style;
            s.setProperty("line-height", "1.0");
            result = s.getPropertyValue("line-height");
        """).AsString.Should().Be("1");
    }

    [TestMethod]
    public void SetProperty_rejects_invalid_decimal()
    {
        var (rt, _) = BuildEnv(".foo {}");
        Eval(rt, """
            var s = document.styleSheets[0].cssRules[0].style;
            s.setProperty("line-height", "0");
            s.setProperty("line-height", "1.");
            result = s.getPropertyValue("line-height");
        """).AsString.Should().Be("0");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstyledeclaration-setproperty", section: "6.6.1")]
    [SpecFact]
    public void SetProperty_null_value_removes_the_declaration()
    {
        var (rt, _) = BuildEnv(".foo { --test: blue; }");
        Eval(rt, """
            var s = document.styleSheets[0].cssRules[0].style;
            s.setProperty('--test', null);
            result = s.getPropertyValue('--test');
            """).AsString.Should().BeEmpty();
    }

    [TestMethod]
    public void SelectorText_setter_round_trips_anb()
    {
        var (rt, _) = BuildEnv("foo { color: blue; }");
        Eval(rt, """
            var rule = document.styleSheets[0].cssRules[0];
            rule.selectorText = ":nth-child(odd)";
            result = rule.selectorText;
        """).AsString.Should().Be(":nth-child(2n+1)");
    }

    [TestMethod]
    public void SelectorText_setter_rejects_invalid_keeping_previous()
    {
        var (rt, _) = BuildEnv("foo { color: blue; }");
        Eval(rt, """
            var rule = document.styleSheets[0].cssRules[0];
            rule.selectorText = "foo";
            rule.selectorText = ":nth-child(+ n)";
            result = rule.selectorText;
        """).AsString.Should().Be("foo");
    }

    [TestMethod]
    public void Style_zIndex_camelcase_accessor_round_trips()
    {
        var (rt, _) = BuildEnv("foo { z-index: 0; }");
        Eval(rt, """
            var rule = document.styleSheets[0].cssRules[0];
            rule.style.zIndex = "12345";
            result = rule.style.zIndex;
        """).AsString.Should().Be("12345");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstyleproperties-camel-cased-attribute", section: "6.7.1")]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstyleproperties-webkit-cased-attribute", section: "6.7.1")]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstyleproperties-dashed-attribute", section: "6.7.1")]
    [SpecFact]
    public void Inline_rule_and_computed_declarations_expose_every_supported_property()
    {
        var (rt, _) = BuildEnv("foo { white-space: nowrap; }");
        Eval(rt, """
            var el = document.createElement('div');
            document.body.appendChild(el);
            var rule = document.styleSheets[0].cssRules[0];
            var names = ['whiteSpace', 'white-space', 'whiteSpaceCollapse', 'textWrap', 'margin', 'font', 'transform',
                'transformOrigin', 'transitionDuration', 'animationName', 'backgroundImage', 'borderRadius', 'boxSizing',
                'float', 'cssFloat', 'verticalAlign', 'writingMode', 'pointerEvents', 'clipPath', 'translate', 'rotate',
                'scale', 'webkitTransform', 'WebkitTransform', '-webkit-transform', 'containerType', 'aspectRatio',
                'paddingInline', 'borderInlineStart', 'insetInline', 'notAProperty', 'webkitNotAProperty', 'MozTransform'];
            result = names.map(function (n) {
                return n + '=' + [typeof el.style[n], typeof rule.style[n], typeof getComputedStyle(el)[n]].join();
            }).join(' ') + ' rule.whiteSpace=' + rule.style.whiteSpace;
            """).AsString.Should().Be(
            "whiteSpace=string,string,string white-space=string,string,string whiteSpaceCollapse=string,string,string " +
            "textWrap=string,string,string margin=string,string,string font=string,string,string " +
            "transform=string,string,string transformOrigin=string,string,string transitionDuration=string,string,string " +
            "animationName=string,string,string backgroundImage=string,string,string borderRadius=string,string,string " +
            "boxSizing=string,string,string float=string,string,string cssFloat=string,string,string " +
            "verticalAlign=string,string,string writingMode=string,string,string pointerEvents=string,string,string " +
            "clipPath=string,string,string translate=string,string,string rotate=string,string,string " +
            "scale=string,string,string webkitTransform=string,string,string WebkitTransform=string,string,string " +
            "-webkit-transform=string,string,string containerType=string,string,string aspectRatio=string,string,string " +
            "paddingInline=string,string,string borderInlineStart=string,string,string insetInline=string,string,string " +
            "notAProperty=undefined,undefined,undefined webkitNotAProperty=undefined,undefined,undefined " +
            "MozTransform=undefined,undefined,undefined rule.whiteSpace=nowrap");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-window-getcomputedstyle", section: "9")]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#cssstyledeclaration", section: "6.7")]
    [SpecFact]
    public void Computed_declaration_lists_its_longhands_and_is_read_only()
    {
        var (rt, _) = BuildEnv("foo { color: red; }");
        Eval(rt, """
            var el = document.createElement('div');
            document.body.appendChild(el);
            var cs = getComputedStyle(el);
            var log = [cs instanceof CSSStyleDeclaration, cs instanceof CSSStyleProperties,
                Object.getPrototypeOf(cs) === Object.getPrototypeOf(getComputedStyle(document.body)),
                JSON.stringify(cs.cssText), cs.parentRule, JSON.stringify(cs.getPropertyPriority('color')),
                cs.length > 200, cs.item(0), cs[0], JSON.stringify(cs.item(cs.length)), cs[cs.length],
                cs.item(cs.length - 1) < cs.item(0) ? 'unsorted' : 'sorted'];
            function attempt(f) { try { f(); return 'no throw'; } catch (e) { return e.name; } }
            log.push(attempt(function () { cs.setProperty('color', 'red'); }));
            log.push(attempt(function () { cs.removeProperty('color'); }));
            log.push(attempt(function () { cs.color = 'red'; }));
            log.push(attempt(function () { cs.cssFloat = 'left'; }));
            log.push(attempt(function () { cs.cssText = 'color: red'; }));
            log.push(attempt(function () { cs.getPropertyValue.call({}, 'color'); }));
            var rule = document.styleSheets[0].cssRules[0];
            log.push(rule.style.parentRule.selectorText, el.style.parentRule, rule.style.length, rule.style[0]);
            result = log.join('|');
            """).AsString.Should().Be(
            "true|true|true|\"\"||\"\"|true|accent-color|accent-color|\"\"||sorted|" +
            "NoModificationAllowedError|NoModificationAllowedError|NoModificationAllowedError|NoModificationAllowedError|" +
            "NoModificationAllowedError|TypeError|foo||1|color");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-cssstylesheet", section: "6.1.2")]
    [SpecFact]
    public void Constructed_sheet_is_a_CSSStyleSheet_and_replaceSync_sets_its_rules()
    {
        var (rt, _) = BuildEnv("");
        Eval(rt, """
            var s = new CSSStyleSheet({ disabled: true });
            s.replaceSync('.a { color: red } @import url(x.css); .b { }');
            result = [s instanceof CSSStyleSheet, s instanceof StyleSheet, s.disabled, s.ownerNode,
                s.cssRules.length, s.cssRules[1].selectorText].join();
            """).AsString.Should().Be("true,true,true,,2,.b");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-insertrule", section: "6.1.2")]
    [SpecFact]
    public void InsertRule_validates_selectors_the_way_github_feature_checks_do()
    {
        var (rt, _) = BuildEnv("");
        Eval(rt, """
            function supports(selector) {
                try { var s = new CSSStyleSheet(); s.insertRule(selector + '{}'); s.deleteRule(0); return true; }
                catch (e) { return e.name; }
            }
            var s = new CSSStyleSheet();
            var index = s.insertRule('.x { color: red }', 0);
            var rangeError;
            try { s.insertRule('.y {}', 5); } catch (e) { rangeError = e.name; }
            result = [supports(':is(a)'), supports(':nth-child(+ n)'), index, rangeError].join();
            """).AsString.Should().Be("true,SyntaxError,0,IndexSizeError");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-replacesync", section: "6.1.2")]
    [SpecFact]
    public void ReplaceSync_and_replace_reject_a_style_element_sheet()
    {
        var (rt, _) = BuildEnv(".foo { color: red; }");
        Eval(rt, """
            var sheet = document.styleSheets[0];
            var name;
            try { sheet.replaceSync('.bar {}'); } catch (e) { name = e.name; }
            result = name + ',' + (sheet === document.querySelector('style').sheet) + ',' + sheet.cssRules[0].selectorText;
            """).AsString.Should().Be("NotAllowedError,true,.foo");
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-replace", section: "6.1.2")]
    [SpecFact]
    public void Replace_resolves_with_the_sheet()
    {
        var (rt, _) = BuildEnv("");
        Eval(rt, """
            var s = new CSSStyleSheet();
            var p = s.replace('.a {}');
            result = (p instanceof Promise) + ',' + s.cssRules.length;
            p.then(function (v) { globalThis.same = v === s; });
            """).AsString.Should().Be("true,1");
        Eval(rt, "result = globalThis.same;").Should().Be(JsValue.True);
    }

    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-documentorshadowroot-adoptedstylesheets", section: "6.1.4")]
    [SpecFact]
    public void AdoptedStyleSheets_is_an_observable_array_of_constructed_sheets()
    {
        var (rt, doc) = BuildEnv(".foo { color: red; }");
        Eval(rt, """
            var a = document.adoptedStyleSheets;
            var P = new CSSStyleSheet();
            P.replaceSync(':where([popover]) { display: none }');
            document.adoptedStyleSheets = [P, ...document.adoptedStyleSheets];
            var Q = new CSSStyleSheet();
            document.adoptedStyleSheets.push(Q);
            var errors = [];
            try { document.adoptedStyleSheets = [document.styleSheets[0]]; } catch (e) { errors.push(e.name); }
            try { document.adoptedStyleSheets.push({}); } catch (e) { errors.push(e.name); }
            try { document.adoptedStyleSheets[5] = P; } catch (e) { errors.push('index'); }
            result = [Array.isArray(a), a === document.adoptedStyleSheets, a.length, a[0] === P, a[1] === Q,
                errors.join('/')].join();
            """).AsString.Should().Be("true,true,2,true,true,NotAllowedError/TypeError");
        Starling.Css.Cssom.DocumentOrShadowRoot.GetAdoptedStyleSheets(doc).Should().HaveCount(2);
    }
}
