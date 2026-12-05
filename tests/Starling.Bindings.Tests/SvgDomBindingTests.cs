// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("svg2", "https://svgwg.org/svg2-draft/types.html#InterfaceSVGElement", "4.4")]
public sealed class SvgDomBindingTests
{
    private const string Svg = "'http://www.w3.org/2000/svg'";

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/struct.html#InterfaceSVGSVGElement", "5.13")]
    public void CreateElementNS_gives_each_element_its_interface_prototype()
    {
        Eval($$"""
            var names = { svg: 'SVGSVGElement', rect: 'SVGRectElement', circle: 'SVGCircleElement',
                path: 'SVGPathElement', g: 'SVGGElement', text: 'SVGTextElement', tspan: 'SVGTSpanElement',
                linearGradient: 'SVGLinearGradientElement', clipPath: 'SVGClipPathElement', mask: 'SVGMaskElement',
                foreignObject: 'SVGForeignObjectElement', a: 'SVGAElement', use: 'SVGUseElement' };
            var out = [];
            for (var tag in names) {
                var e = document.createElementNS({{Svg}}, tag);
                out.push(tag + ':' + (Object.getPrototypeOf(e) === window[names[tag]].prototype));
            }
            result = out.join();
            """).AsString.Should().Be(
            "svg:true,rect:true,circle:true,path:true,g:true,text:true,tspan:true,linearGradient:true,clipPath:true,mask:true,foreignObject:true,a:true,use:true");
    }

    [SpecFact]
    public void Prototype_chain_runs_from_the_shape_to_Element()
    {
        Eval($$"""
            var r = document.createElementNS({{Svg}}, 'rect');
            result = [r instanceof SVGRectElement, r instanceof SVGGeometryElement, r instanceof SVGGraphicsElement,
                r instanceof SVGElement, r instanceof Element,
                Object.getPrototypeOf(SVGRectElement) === SVGGeometryElement,
                Object.getPrototypeOf(SVGGraphicsElement.prototype) === SVGElement.prototype].join();
            """).AsString.Should().Be("true,true,true,true,true,true,true");
    }

    [SpecFact]
    public void Unknown_and_wrong_case_local_names_are_plain_SVGElements()
    {
        Eval($$"""
            var unknown = document.createElementNS({{Svg}}, 'blink');
            var upper = document.createElementNS({{Svg}}, 'RECT');
            result = [Object.getPrototypeOf(unknown) === SVGElement.prototype,
                Object.getPrototypeOf(upper) === SVGElement.prototype].join();
            """).AsString.Should().Be("true,true");
    }

    [SpecFact]
    public void Parsed_cloned_and_DOMParser_elements_get_their_interface()
    {
        Eval("""
            document.body.innerHTML = '<svg><linearGradient id=g></linearGradient><rect/></svg>';
            var svg = document.body.firstChild;
            var clone = svg.cloneNode(true);
            var parsed = new DOMParser().parseFromString('<svg xmlns="http://www.w3.org/2000/svg"><circle/></svg>', 'image/svg+xml');
            result = [svg instanceof SVGSVGElement, svg.firstChild instanceof SVGLinearGradientElement,
                clone.lastChild instanceof SVGRectElement, parsed.documentElement.firstChild instanceof SVGCircleElement,
                parsed.rootElement instanceof SVGSVGElement, document.rootElement].join();
            """).AsString.Should().Be("true,true,true,true,true,");
    }

    [SpecFact]
    public void Interface_objects_are_not_constructible()
    {
        Eval("""
            var out = [];
            for (var name of ['SVGRectElement', 'SVGLength', 'SVGNumberList', 'SVGTransform', 'SVGUnitTypes']) {
                try { new window[name](); out.push('none'); } catch (e) { out.push(e.constructor.name); }
            }
            result = out.join();
            """).AsString.Should().Be("TypeError,TypeError,TypeError,TypeError,TypeError");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/types.html#InterfaceSVGAnimatedLength", "4.6.5")]
    public void Animated_length_reflects_the_attribute_both_ways()
    {
        Eval($$"""
            var r = document.createElementNS({{Svg}}, 'rect');
            var width = r.width.baseVal;
            var before = [width.value, width.unitType];
            r.setAttribute('width', '2in');
            var parsed = [width.value, width.valueInSpecifiedUnits, width.unitType, r.width.animVal.valueAsString];
            width.value = 50;
            var written = [r.getAttribute('width'), width.unitType];
            width.valueAsString = '10mm';
            var text = r.getAttribute('width');
            r.setAttribute('width', 'bogus');
            var bogus = width.value;
            r.setAttribute('width', '7');
            r.removeAttribute('width');
            result = [before, parsed, written, text, bogus, width.value, r.width.animVal.value, r.width.baseVal === width].join('|');
            """).AsString.Should().Be("0,1|192,2,8,2in|50,1|10mm|0|0|0|true");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/types.html#InterfaceSVGLength", "4.5.2")]
    public void Length_unit_conversion_and_errors()
    {
        Eval($$"""
            var svg = document.createElementNS({{Svg}}, 'svg');
            var length = svg.createSVGLength();
            length.newValueSpecifiedUnits(SVGLength.SVG_LENGTHTYPE_IN, 1);
            length.convertToSpecifiedUnits(SVGLength.SVG_LENGTHTYPE_PT);
            var out = [length.valueAsString, length.value];
            function name(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            out.push(name(() => length.valueAsString = '1furlong'));
            out.push(name(() => length.newValueSpecifiedUnits(0, 1)));
            out.push(name(() => length.convertToSpecifiedUnits(11)));
            var rect = document.createElementNS({{Svg}}, 'rect');
            out.push(name(() => rect.width.animVal.value = 3));
            out.push(name(() => length.value = Infinity));
            result = out.join();
            """).AsString.Should().Be("72pt,96,SyntaxError,NotSupportedError,NotSupportedError,NoModificationAllowedError,TypeError");
    }

    [SpecFact]
    public void Percentages_resolve_against_the_viewBox_of_the_nearest_svg()
    {
        Eval($$"""
            var svg = document.createElementNS({{Svg}}, 'svg');
            svg.setAttribute('viewBox', '0 0 200 100');
            var rect = document.createElementNS({{Svg}}, 'rect');
            svg.appendChild(rect);
            rect.setAttribute('width', '50%');
            rect.setAttribute('height', '50%');
            var detached = svg.createSVGLength();
            detached.valueAsString = '30%';
            var lone = document.createElementNS({{Svg}}, 'rect');
            lone.setAttribute('x', '10%');
            var error;
            try { lone.x.baseVal.value; } catch (e) { error = e.name; }
            result = [rect.width.baseVal.value, rect.height.baseVal.value, detached.value, error].join();
            """).AsString.Should().Be("100,50,30,NotSupportedError");
    }

    [SpecFact]
    public void Lacuna_values_of_unset_attributes()
    {
        Eval($$"""
            function make(tag) { return document.createElementNS({{Svg}}, tag); }
            var svg = make('svg'), lg = make('linearGradient'), rg = make('radialGradient'), mask = make('mask'), marker = make('marker');
            result = [svg.width.baseVal.valueAsString, lg.x2.baseVal.valueAsString, lg.x1.baseVal.valueAsString,
                rg.cx.baseVal.valueAsString, rg.fr.baseVal.valueAsString, mask.x.baseVal.valueAsString,
                mask.width.baseVal.valueAsString, marker.markerWidth.baseVal.valueAsString,
                lg.gradientUnits.baseVal, lg.spreadMethod.baseVal, marker.markerUnits.baseVal,
                make('clipPath').clipPathUnits.baseVal, make('pattern').patternContentUnits.baseVal].join();
            """).AsString.Should().Be("100%,100%,0%,50%,0%,-10%,120%,3,2,1,2,1,1");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/types.html#InterfaceSVGAnimatedEnumeration", "4.6.2")]
    public void Animated_enumeration_reflects_keywords_and_rejects_unknown_values()
    {
        Eval($$"""
            var g = document.createElementNS({{Svg}}, 'linearGradient');
            g.gradientUnits.baseVal = SVGUnitTypes.SVG_UNIT_TYPE_USERSPACEONUSE;
            var written = g.getAttribute('gradientUnits');
            g.setAttribute('spreadMethod', 'reflect');
            var read = g.spreadMethod.animVal;
            g.setAttribute('spreadMethod', 'REFLECT');
            var invalid = g.spreadMethod.baseVal;
            var errors = [];
            for (var v of [0, 4]) { try { g.spreadMethod.baseVal = v; } catch (e) { errors.push(e.constructor.name); } }
            result = [written, read, invalid, errors, g.getAttribute('spreadMethod')].join();
            """).AsString.Should().Be("userSpaceOnUse,2,1,TypeError,TypeError,REFLECT");
    }

    [SpecFact]
    public void Marker_orient_reflects_through_orientType_and_orientAngle()
    {
        Eval($$"""
            var m = document.createElementNS({{Svg}}, 'marker');
            var initial = [m.orientType.baseVal, m.orientAngle.baseVal.value, m.orient];
            m.setAttribute('orient', '1rad');
            var angle = [m.orientType.baseVal, m.orientAngle.baseVal.unitType, m.orientAngle.baseVal.valueInSpecifiedUnits];
            m.setOrientToAuto();
            var auto = [m.orientType.baseVal, m.getAttribute('orient')];
            m.orientAngle.baseVal.value = 45;
            var deg = [m.getAttribute('orient'), m.orientType.baseVal];
            m.orientType.baseVal = SVGMarkerElement.SVG_MARKER_ORIENT_AUTO_START_REVERSE;
            result = [initial, angle, auto, deg, m.getAttribute('orient')].join('|');
            """).AsString.Should().Be("2,0,0|2,3,1|1,auto|45,2|auto-start-reverse");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/types.html#ListInterfaces", "4.5.4")]
    public void Number_list_keeps_item_identity_and_reserializes()
    {
        Eval($$"""
            var t = document.createElementNS({{Svg}}, 'text');
            t.setAttribute('rotate', '10, 20 30');
            var list = t.rotate.baseVal;
            var first = list.getItem(0);
            t.setAttribute('rotate', '11 21');
            var sync = [list.length, first === list[0], first.value];
            var svg = document.createElementNS({{Svg}}, 'svg');
            var n = svg.createSVGNumber();
            n.value = 5;
            var appended = list.appendItem(n);
            var again = list.appendItem(n);
            var out = [sync, appended === n, again === n, t.getAttribute('rotate')];
            list[0] = svg.createSVGNumber();
            out.push(t.getAttribute('rotate'), first.value);
            first.value = 99;
            out.push(t.getAttribute('rotate'));
            var removed = list.removeItem(0);
            out.push(list.numberOfItems, t.getAttribute('rotate'));
            try { list.getItem(10); } catch (e) { out.push(e.name); }
            try { t.rotate.animVal.clear(); } catch (e) { out.push(e.name); }
            list.insertItemBefore(svg.createSVGNumber(), 100);
            out.push(t.getAttribute('rotate'));
            list.clear();
            out.push(t.getAttribute('rotate'), list.length);
            result = out.join('|');
            """).AsString.Should().Be(
            "2,true,11|true|false|11 21 5 5|0 21 5 5|11|0 21 5 5|3|21 5 5|IndexSizeError|NoModificationAllowedError|21 5 5 0||0");
    }

    [SpecFact]
    public void Length_list_and_string_list_reflect_their_attributes()
    {
        Eval($$"""
            var t = document.createElementNS({{Svg}}, 'text');
            t.setAttribute('x', '1 2cm 50%');
            var x = t.x.baseVal;
            var units = [x.length, x[1].unitType, x[2].valueAsString];
            x.getItem(0).value = 7;
            var g = document.createElementNS({{Svg}}, 'g');
            g.setAttribute('systemLanguage', 'en, fr');
            var langs = g.systemLanguage;
            langs.appendItem('de');
            var items = [langs.length, langs[1], g.getAttribute('systemLanguage')];
            langs[0] = 'es';
            result = [units, t.getAttribute('x'), items, g.getAttribute('systemLanguage'), g.requiredExtensions.length].join('|');
            """).AsString.Should().Be("3,6,50%|7 2cm 50%|3,fr,en fr de|es fr de|0");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/coords.html#InterfaceSVGTransformList", "8.14.3")]
    public void Transform_list_parses_and_reflects()
    {
        Eval($$"""
            var g = document.createElementNS({{Svg}}, 'g');
            g.setAttribute('transform', 'translate(10,20) rotate(90 5 5) scale(2)');
            var list = g.transform.baseVal;
            var t = list.getItem(1);
            var parsed = [list.length, list[0].type, t.type, t.angle, Math.round(t.matrix.e), list[2].matrix.d];
            t.setTranslate(3, 4);
            var written = g.getAttribute('transform');
            list[0].matrix.a = 5;
            var matrix = [g.getAttribute('transform'), list[0].type];
            var consolidated = list.consolidate();
            var product = [list.length, consolidated.type, consolidated.matrix.e, consolidated.matrix.f];
            g.setAttribute('transform', 'translate(1');
            result = [parsed, written, matrix, product, list.length, g.transform === g.transform].join('|');
            """).AsString.Should().Be(
            "3,2,4,90,10,2|translate(10 20) translate(3 4) scale(2 2)|matrix(5 0 0 1 10 20) translate(3 4) scale(2 2),1|1,1,25,24|0|true");
    }

    [SpecFact]
    public void Transform_factories_and_read_only_animVal()
    {
        Eval($$"""
            var svg = document.createElementNS({{Svg}}, 'svg');
            var t = svg.createSVGTransform();
            var fresh = [t.type, t.matrix.a, t.matrix === t.matrix];
            var m = svg.createSVGTransformFromMatrix({ a: 2, f: 3 });
            var fromMatrix = [m.type, m.matrix.a, m.matrix.f];
            var errors = [];
            try { svg.createSVGTransformFromMatrix({ a: 1, m11: 2 }); } catch (e) { errors.push(e.constructor.name); }
            svg.setAttribute('transform', 'scale(3)');
            try { svg.transform.animVal[0].matrix.a = 1; } catch (e) { errors.push(e.name); }
            try { svg.transform.animVal[0].setScale(1, 1); } catch (e) { errors.push(e.name); }
            t.setMatrix({ e: 9 });
            result = [fresh, fromMatrix, errors, t.matrix.e, svg.createSVGPoint().w, svg.createSVGMatrix().isIdentity,
                svg.createSVGRect().width].join('|');
            """).AsString.Should().Be(
            "1,1,true|1,2,3|TypeError,NoModificationAllowedError,NoModificationAllowedError|9|1|true|0");
    }

    [SpecFact]
    [Spec("svg2", "https://svgwg.org/svg2-draft/shapes.html#InterfaceSVGPointList", "10.10.1")]
    public void Point_list_reflects_points()
    {
        Eval($$"""
            var p = document.createElementNS({{Svg}}, 'polygon');
            p.setAttribute('points', '0,0 10,0 10 10 5');
            var list = p.points;
            var parsed = [list.length, list[2].x, list[2].y, list === p.points, p.animatedPoints !== list];
            list[1].x = 20;
            var moved = p.getAttribute('points');
            var point = new DOMPoint(1, 2);
            var appended = list.appendItem(point) === point;
            result = [parsed, moved, appended, p.getAttribute('points')].join('|');
            """).AsString.Should().Be("3,10,10,true,true|0,0 20,0 10,10|true|0,0 20,0 10,10 1,2");
    }

    [SpecFact]
    public void ViewBox_and_preserveAspectRatio_reflect()
    {
        Eval($$"""
            var svg = document.createElementNS({{Svg}}, 'svg');
            var box = svg.viewBox.baseVal;
            var empty = [box.width, svg.viewBox.animVal.height];
            svg.setAttribute('viewBox', '1 2 30 40');
            var parsed = [box.x, box.height, svg.viewBox.animVal.width];
            box.width = 60;
            var par = svg.preserveAspectRatio.baseVal;
            var initial = [par.align, par.meetOrSlice];
            par.align = SVGPreserveAspectRatio.SVG_PRESERVEASPECTRATIO_XMINYMAX;
            var error;
            try { par.meetOrSlice = 0; } catch (e) { error = e.constructor.name; }
            result = [empty, parsed, svg.getAttribute('viewBox'), initial, svg.getAttribute('preserveAspectRatio'), error].join('|');
            """).AsString.Should().Be("0,0|1,40,30|1 2 60 40|6,1|xMinYMax meet|TypeError");
    }

    [SpecFact]
    public void Animated_strings_numbers_and_href()
    {
        Eval($$"""
            var use = document.createElementNS({{Svg}}, 'use');
            use.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', '#old');
            var xlink = use.href.baseVal;
            use.href.baseVal = '#new';
            var written = [use.getAttributeNS('http://www.w3.org/1999/xlink', 'href'), use.hasAttribute('href')];
            var stop = document.createElementNS({{Svg}}, 'stop');
            stop.setAttribute('offset', '50%');
            var offset = stop.offset.baseVal;
            stop.offset.baseVal = 0.25;
            var a = document.createElementNS({{Svg}}, 'a');
            a.className.baseVal = 'x y';
            a.setAttribute('rel', 'noopener');
            result = [xlink, written, offset, stop.getAttribute('offset'), a.getAttribute('class'), a.className.animVal,
                a.relList.length, a.target.baseVal, typeof a.href].join('|');
            """).AsString.Should().Be("#old|#new,false|0.5|0.25|x y|x y|1||object");
    }

    [SpecFact]
    public void Svg_element_tree_members()
    {
        Eval($$"""
            document.body.innerHTML = '<svg id=outer><g><svg id=inner><rect id=r /></svg><circle id=c /></g></svg>';
            var outer = document.getElementById('outer');
            var rect = document.getElementById('r');
            result = [rect.ownerSVGElement.id, rect.viewportElement.id, outer.ownerSVGElement, outer.getElementById('c').id,
                outer.getElementById('outer'), outer.suspendRedraw(10)].join();
            """).AsString.Should().Be("inner,inner,,c,,1");
    }

    private static JsValue Eval(string source)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
