// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class CssTypedOmScriptTests
{
    private const string Spec = "https://drafts.css-houdini.org/css-typed-om-1/";

    private static (JsRuntime Runtime, Element Div) NewSession()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        var div = doc.CreateElement("div");
        div.SetAttribute("id", "d");
        doc.AppendChild(html);
        html.AppendChild(body);
        body.AppendChild(div);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        return (runtime, div);
    }

    private static string Run(JsRuntime runtime, string body)
    {
        string source = "try { result = String((function(){ " + body + " })()); } catch (e) { result = 'threw ' + (e && e.name); }";
        var program = new JsParser(source).ParseProgram();
        new JsVm(runtime).Run(JsCompiler.Compile(program));
        return runtime.GetGlobal("result").AsString;
    }

    private static string Run(string body) => Run(NewSession().Runtime, body);

    [Spec("css-typed-om-1", Spec + "#stylevalue-objects", "2")]
    [SpecFact]
    public void Abstract_interfaces_are_not_constructible_and_values_have_IDL_prototypes()
    {
        Run("return typeof CSSStyleValue + typeof CSSMathValue + typeof StylePropertyMap;").Should().Be("functionfunctionfunction");
        Run("new CSSStyleValue();").Should().Be("threw TypeError");
        Run("new CSSNumericValue();").Should().Be("threw TypeError");
        Run("return Object.prototype.toString.call(CSS.px(1));").Should().Be("[object CSSUnitValue]");
        Run("return CSS.px(1) instanceof CSSNumericValue && CSS.px(1) instanceof CSSStyleValue;").Should().Be("true");
        Run("return new CSSUnitValue(2, 'em').toString();").Should().Be("2em");
    }

    [Spec("css-typed-om-1", Spec + "#numeric-factory", "4.3.5")]
    [SpecFact]
    public void Every_unit_factory_returns_a_unit_value_in_its_unit()
    {
        Run("return [CSS.Q(1).unit, CSS.kHz(1).unit, CSS.percent(1).unit, CSS.number(1).unit, CSS.cqmax(1).unit, CSS.fr(1).unit].join();")
            .Should().Be("Q,kHz,percent,number,cqmax,fr");
        Run("return CSS.px(NaN);").Should().Be("threw TypeError");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-add", "4.3.1")]
    [SpecFact]
    public void Arithmetic_builds_math_values_with_numeric_arrays()
    {
        Run("""
            var sum = CSS.px(1).add(CSS.em(2), 3 === 3 ? CSS.vw(3) : 0);
            return [sum instanceof CSSMathSum, sum.operator, sum.values.length, sum.values[1].unit, [...sum.values].length, sum.toString()].join('|');
            """).Should().Be("true|sum|3|em|3|calc(1px + 2em + 3vw)");
        Run("return CSS.px(2).mul(3).toString();").Should().Be("6px");
        Run("return CSS.px(1).div(0);").Should().Be("threw RangeError");
        Run("return CSS.px(1).add(CSS.s(1));").Should().Be("threw TypeError");
        Run("return CSS.px(1).equals(CSS.px(1), CSS.px(1));").Should().Be("true");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-type", "4.3.1")]
    [SpecFact]
    public void Type_returns_the_numeric_type_dictionary()
    {
        Run("return JSON.stringify(CSS.px(1).add(CSS.percent(1)).type());").Should().Be("{\"length\":1,\"percentHint\":\"length\"}");
        Run("return JSON.stringify(CSS.px(1).mul(CSS.px(1)).type());").Should().Be("{\"length\":2}");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssnumericvalue-to", "4.3.1")]
    [SpecFact]
    public void To_and_toSum_convert_units_or_throw_the_spec_errors()
    {
        Run("return CSS.in(1).to('px').value;").Should().Be("96");
        Run("return CSS.px(1).to('s');").Should().Be("threw TypeError");
        Run("return CSS.px(1).to('parsec');").Should().Be("threw SyntaxError");
        Run("return CSS.px(1).add(CSS.in(1), CSS.em(1)).toSum('px', 'em').toString();").Should().Be("calc(97px + 1em)");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssmathsum-cssmathsum", "4.3.4")]
    [SpecFact]
    public void Math_constructors_rectify_numbers_and_reject_empty_operands()
    {
        Run("return new CSSMathSum(1, 2).toString();").Should().Be("calc(1 + 2)");
        Run("return new CSSMathSum();").Should().Be("threw SyntaxError");
        Run("return new CSSMathNegate(CSS.px(1)).value.unit;").Should().Be("px");
        Run("return new CSSMathClamp(CSS.px(1), CSS.em(2), CSS.px(3)).toString();").Should().Be("clamp(1px, 2em, 3px)");
        Run("return CSSNumericValue.parse('calc(1px + 2em)').values.length;").Should().Be("2");
        Run("return CSSNumericValue.parse('auto');").Should().Be("threw SyntaxError");
    }

    [Spec("css-typed-om-1", Spec + "#unparsedvalue-objects", "4.1")]
    [SpecFact]
    public void Unparsed_values_are_indexed_iterable_and_writable()
    {
        Run("""
            var v = new CSSUnparsedValue(['a(', new CSSVariableReferenceValue('--x', new CSSUnparsedValue(['1'])), ')']);
            v[3] = 'b';
            v[0] = 'c(';
            return [v.length, v[1].variable, v[1].fallback.length, [...v].length, v.toString()].join('|');
            """).Should().Be("4|--x|1|4|c(var(--x, 1))b");
        Run("var v = new CSSUnparsedValue([]); v[2] = 'x'; return v.length;").Should().Be("threw RangeError");
        Run("return new CSSVariableReferenceValue('x');").Should().Be("threw TypeError");
        Run("return CSSStyleValue.parse('width', 'var(--w)') instanceof CSSUnparsedValue;").Should().Be("true");
    }

    [Spec("css-typed-om-1", Spec + "#transformvalue-objects", "4.4")]
    [SpecFact]
    public void Transform_values_compose_components_into_a_DOMMatrix()
    {
        Run("""
            var t = new CSSTransformValue([new CSSTranslate(CSS.px(5), CSS.px(6)), new CSSScale(2, 2)]);
            var m = t.toMatrix();
            return [m instanceof DOMMatrix, m.m41, m.a, t.is2D, t.length, t.toString()].join('|');
            """).Should().Be("true|5|2|true|2|translate(5px, 6px) scale(2)");
        Run("return new CSSTransformValue([]);").Should().Be("threw TypeError");
        Run("return new CSSRotate(CSS.deg(45)).toString();").Should().Be("rotate(45deg)");
        Run("var r = new CSSRotate(1, 0, 0, CSS.deg(45)); r.y = 2; return r.is2D + ' ' + r.y.value;").Should().Be("false 2");
        Run("return new CSSRotate(1, 0);").Should().Be("threw TypeError");
        Run("return new CSSPerspective('none').length instanceof CSSKeywordValue;").Should().Be("true");
        Run("return new CSSMatrixComponent(new DOMMatrix([1, 0, 0, 1, 5, 6])).toString();").Should().Be("matrix(1, 0, 0, 1, 5, 6)");
        Run("return new CSSMatrixComponent(new DOMMatrix(), { is2D: false }).is2D;").Should().Be("false");
        Run("return CSSStyleValue.parse('transform', 'rotate(90deg)') instanceof CSSTransformValue;").Should().Be("true");
    }

    [Spec("css-typed-om-1", Spec + "#declared-stylepropertymap-objects", "3.2")]
    [SpecFact]
    public void AttributeStyleMap_is_the_same_object_and_writes_the_style_attribute()
    {
        var (runtime, div) = NewSession();

        Run(runtime, """
            var el = document.getElementById('d');
            var map = el.attributeStyleMap;
            map.set('width', CSS.px(20));
            map.append('transition-duration', '1s', CSS.s(2));
            return [map === el.attributeStyleMap, map instanceof StylePropertyMap, map.size, map.get('width').value,
                map.getAll('transition-duration').length, [...map].map(e => e[0]).join()].join('|');
            """).Should().Be("true|true|2|20|2|transition-duration,width");

        div.GetAttribute("style").Should().Contain("width: 20px");
        Run(runtime, "document.getElementById('d').attributeStyleMap.set('overscroll-behavior-x', CSS.px(1));").Should().Be("threw TypeError");
        Run(runtime, "document.getElementById('d').attributeStyleMap.set('width', '1px; color: red');").Should().Be("threw TypeError");
        Run(runtime, "return document.getElementById('d').attributeStyleMap.get('nope');").Should().Be("threw TypeError");
        div.GetAttribute("style").Should().NotContain("color");
    }

    [Spec("css-typed-om-1", Spec + "#computed-stylepropertymapreadonly-objects", "3.1")]
    [SpecFact]
    public void ComputedStyleMap_is_read_only()
    {
        Run("""
            var el = document.getElementById('d');
            var map = el.computedStyleMap();
            return [map instanceof StylePropertyMapReadOnly, map instanceof StylePropertyMap, typeof map.set, map === el.computedStyleMap()].join('|');
            """).Should().Be("true|false|undefined|true");
    }

    [Spec("css-typed-om-1", Spec + "#declared-stylepropertymap-objects", "3.2")]
    [SpecFact]
    public void A_style_rule_styleMap_reads_and_writes_the_rule()
    {
        Run("""
            var sheet = new CSSStyleSheet();
            sheet.insertRule('p { width: 1px }');
            var rule = sheet.cssRules[0];
            var before = rule.styleMap.get('width').value;
            rule.styleMap.set('width', CSS.px(7));
            return [before, rule.style.width, rule.styleMap === rule.styleMap].join('|');
            """).Should().Be("1|7px|true");
    }

    [Spec("css-typed-om-1", Spec + "#unparsedvalue-objects", "4.1")]
    [SpecFact]
    public void An_endless_sequence_argument_throws_RangeError()
    {
        Run("""
            var endless = { [Symbol.iterator]() { return { next() { return { value: 'a', done: false }; } }; } };
            return new CSSUnparsedValue(endless);
            """).Should().Be("threw RangeError");
    }

    [Spec("css-typed-om-1", Spec + "#dom-cssstylevalue-parse", "2")]
    [SpecFact]
    public void Deeply_nested_css_text_throws_TypeError()
    {
        Run("return CSSStyleValue.parse('width', 'calc' + '('.repeat(100000) + '1px' + ')'.repeat(100000));").Should().Be("threw TypeError");
    }
}
