// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("geometry", "https://drafts.csswg.org/geometry/")]
public sealed class GeometryBindingTests
{
    private static string Run(string source)
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser(source).ParseProgram()));
        return JsValue.ToStringValue(runtime.GetGlobal("result"));
    }

    // Records the error's constructor or DOMException name, or "none".
    private const string Throws = """
        function throws(f) {
            try { f(); return 'none'; }
            catch (e) { return e instanceof DOMException ? e.name : e.constructor.name; }
        }
        function point(p) { return [p.x, p.y, p.z, p.w].join(','); }
        function m2d(m) { return [m.a, m.b, m.c, m.d, m.e, m.f].join(','); }
        function near(m, values) { return values.every(function (v, i) { return Math.abs([m.a, m.b, m.c, m.d, m.e, m.f][i] - v) < 1e-12; }); }
        """;

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrix", "6")]
    [SpecFact]
    public void Interfaces_have_the_Web_IDL_shape_and_legacy_aliases()
    {
        Run(Throws + """
            result = [
                Object.getPrototypeOf(DOMPoint.prototype) === DOMPointReadOnly.prototype,
                Object.getPrototypeOf(DOMRect) === DOMRectReadOnly,
                Object.getPrototypeOf(DOMMatrix.prototype) === DOMMatrixReadOnly.prototype,
                Object.prototype.toString.call(new DOMQuad()),
                Object.prototype.toString.call(new DOMMatrix()),
                SVGPoint === DOMPoint, SVGRect === DOMRect, SVGMatrix === DOMMatrix, WebKitCSSMatrix === DOMMatrix,
                Object.getOwnPropertyDescriptor(window, 'SVGMatrix').enumerable,
                throws(function () { new DOMRectList(); }),
                throws(function () { DOMPoint(); }),
                Object.getOwnPropertyDescriptor(DOMPointReadOnly.prototype, 'x').set,
                typeof Object.getOwnPropertyDescriptor(DOMPoint.prototype, 'x').set,
                DOMMatrix.length, DOMQuad.length, DOMPoint.length,
                DOMMatrix.fromFloat32Array.length,
                Object.getOwnPropertyDescriptor(DOMMatrix, 'fromMatrix') !== undefined,
            ].join('|');
            """).Should().Be("true|true|true|[object DOMQuad]|[object DOMMatrix]|true|true|true|true|false|TypeError|TypeError||function|0|0|0|1|true");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#DOMPoint", "2")]
    [SpecFact]
    public void Points_take_defaults_set_only_on_DOMPoint_and_serialize_their_attributes()
    {
        Run(Throws + """
            var ro = new DOMPointReadOnly(1, 2);
            ro.x = 9;
            var p = new DOMPoint(1, 2, 3, 4);
            p.w = NaN;
            var from = DOMPoint.fromPoint({ x: 5, z: -0 });
            var order = [];
            var spy = {};
            ['x', 'y', 'z', 'w'].forEach(function (k) { Object.defineProperty(spy, k, { get: function () { order.push(k); return 1; } }); });
            DOMPointReadOnly.fromPoint(spy);
            result = [
                point(new DOMPoint()), point(ro), point(p), point(from), Object.is(from.z, -0),
                from instanceof DOMPoint, DOMPointReadOnly.fromPoint({}) instanceof DOMPoint,
                JSON.stringify(new DOMPoint(1, 2, 3, 4)), order.join(''),
                throws(function () { DOMPoint.fromPoint(5); }),
            ].join('|');
            """).Should().Be("0,0,0,1|1,2,0,1|1,2,3,NaN|5,0,0,1|true|true|false|{\"x\":1,\"y\":2,\"z\":3,\"w\":4}|wxyz|TypeError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#transform-a-point-with-a-matrix", "2.1")]
    [SpecFact]
    public void MatrixTransform_and_transformPoint_return_a_new_point()
    {
        Run(Throws + """
            var p = new DOMPoint(5, 4);
            var moved = p.matrixTransform(new DOMMatrix([2, 0, 0, 2, 10, 10]));
            var viaInit = p.matrixTransform({ m41: 1, m43: 2 });
            var perspective = new DOMMatrix('perspective(100px)').transformPoint({ z: 50 });
            result = [
                point(moved), point(p), moved instanceof DOMPoint, point(viaInit), point(perspective),
                point(new DOMMatrix('translate(10px, 20px)').transformPoint({ x: 1, y: 1 })),
                throws(function () { p.matrixTransform({ a: 1, m11: 2 }); }),
            ].join('|');
            """).Should().Be("20,18,0,1|5,4,0,1|true|6,4,2,1|0,0,50,0.5|11,21,0,1|TypeError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#DOMRect", "3")]
    [SpecFact]
    public void Rects_compute_NaN_safe_edges_and_serialize_in_declaration_order()
    {
        Run(Throws + """
            var r = new DOMRect(10, 20, -5, -10);
            var ro = new DOMRectReadOnly(1, 2, 3, 4);
            ro.width = 100;
            var nan = new DOMRect(NaN, 0, 1, 1);
            var from = DOMRect.fromRect({ width: 7 });
            var bare = new DOMRect(), bareRo = new DOMRectReadOnly(5);
            result = [
                [bare.x, bare.y, bare.width, bare.height, bare.top, bare.right, bare.bottom, bare.left].join(','),
                [bareRo.x, bareRo.y, bareRo.width, bareRo.height].join(','),
                [r.top, r.right, r.bottom, r.left].join(','), ro.width,
                [nan.left, nan.right, nan.top].join(','),
                [from.x, from.y, from.width, from.height].join(','), from instanceof DOMRect,
                DOMRectReadOnly.fromRect() instanceof DOMRect,
                JSON.stringify(new DOMRect(1, 2, 3, 4)),
            ].join('|');
            """).Should().Be("0,0,0,0,0,0,0,0|5,0,0,0|10,10,20,5|3|NaN,NaN,0|0,0,7,0|true|false|{\"x\":1,\"y\":2,\"width\":3,\"height\":4,\"top\":2,\"right\":4,\"bottom\":6,\"left\":1}");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#DOMQuad", "5")]
    [SpecFact]
    public void Quads_keep_their_points_and_bound_them()
    {
        Run(Throws + """
            var q = new DOMQuad({ x: 40, y: 25 }, { x: 180, y: 8 }, { x: 210, y: 150 }, { x: 10, y: 180 });
            var b = q.getBounds();
            var same = q.p1 === q.p1;
            q.p4.x = -10;
            var fromRect = DOMQuad.fromRect({ x: 2, y: 0, width: 10, height: 10 });
            var fromQuad = DOMQuad.fromQuad({ p1: { x: 1 } });
            var nan = new DOMQuad({ x: NaN }).getBounds();
            var json = JSON.parse(JSON.stringify(new DOMQuad({ x: 1 })));
            result = [
                [b.x, b.y, b.width, b.height].join(','), b instanceof DOMRect, same, q.p1 instanceof DOMPoint,
                q.getBounds().x, point(fromRect.p3), point(fromQuad.p1), point(fromQuad.p2),
                [nan.x, nan.y, nan.width].join(','), point(json.p1), Object.keys(json).join(''),
            ].join('|');
            """).Should().Be("10,8,200,172|true|true|true|-10|12,10,0,1|1,0,0,1|0,0,0,1|NaN,0,NaN|1,0,0,1|p1p2p3p4");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrixreadonly-dommatrixreadonly", "6.3")]
    [SpecFact]
    public void Matrix_constructor_takes_nothing_a_sequence_or_a_transform_list()
    {
        Run(Throws + """
            var three = new DOMMatrix([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);
            var css = new DOMMatrix('translate(10px, 20px) scale(2)');
            var css3d = new DOMMatrix('translate3d(1px, 2px, 3px)');
            var iterable = new DOMMatrix((function* () { yield* [1, 0, 0, 1, 7, 8]; })());
            var stringish = new DOMMatrix({ toString: function () { return 'scale(3)'; } });
            result = [
                new DOMMatrix().isIdentity, new DOMMatrix().is2D, m2d(new DOMMatrix([1, 2, 3, 4, 5, 6])),
                three.is2D, three.m34, three.m43, m2d(css), css.is2D, css3d.is2D, css3d.m43,
                new DOMMatrix('none').isIdentity, new DOMMatrix('').isIdentity, m2d(new DOMMatrix('translateX(1in)')),
                m2d(iterable), stringish.a, new DOMMatrixReadOnly([1, 0, 0, 1, 2, 3]).f,
                throws(function () { new DOMMatrix([1, 2, 3]); }),
                throws(function () { new DOMMatrix('translateX(1em)'); }),
                throws(function () { new DOMMatrix('translate(10%)'); }),
                throws(function () { new DOMMatrix('inherit'); }),
                throws(function () { new DOMMatrix('scale(2) bogus(1)'); }),
                throws(function () { new DOMMatrix(' '); }),
            ].join('|');
            """).Should().Be("true|true|1,2,3,4,5,6|false|12|15|2,0,0,2,10,20|true|false|3|true|true|1,0,0,1,96,0|1,0,0,1,7,8|3|3|TypeError|SyntaxError|SyntaxError|SyntaxError|SyntaxError|SyntaxError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#matrix-validate-and-fixup", "6.1")]
    [SpecFact]
    public void FromMatrix_validates_and_fixes_up_the_dictionary()
    {
        Run(Throws + """
            var order = [];
            var spy = {};
            ['a', 'm11', 'is2D', 'm44', 'f', 'm13'].forEach(function (k) {
                Object.defineProperty(spy, k, { get: function () { order.push(k); return undefined; } });
            });
            DOMMatrix.fromMatrix(spy);
            result = [
                throws(function () { DOMMatrix.fromMatrix({ a: 1, m11: 2 }); }),
                throws(function () { DOMMatrix.fromMatrix({ a: NaN, m11: NaN }); }),
                throws(function () { DOMMatrix.fromMatrix({ f: 0, m42: -0 }); }),
                throws(function () { DOMMatrix.fromMatrix({ is2D: true, m33: 2 }); }),
                throws(function () { DOMMatrix.fromMatrix({ is2D: true, m13: -0 }); }),
                DOMMatrix.fromMatrix({ m13: 1 }).is2D, DOMMatrix.fromMatrix({ m13: 1, is2D: false }).is2D,
                DOMMatrix.fromMatrix({ is2D: false }).is2D, DOMMatrix.fromMatrix({ b: 5 }).m12,
                DOMMatrix.fromMatrix({ m22: 4, d: 4 }).d, DOMMatrixReadOnly.fromMatrix(new DOMMatrix([1, 2, 3, 4, 5, 6])) instanceof DOMMatrix,
                m2d(DOMMatrixReadOnly.fromMatrix(new DOMMatrix([1, 2, 3, 4, 5, 6]))),
                order.join(','),
            ].join('|');
            """).Should().Be("TypeError|none|none|TypeError|none|false|false|false|5|4|false|1,2,3,4,5,6|a,f,m11,is2D,m13,m44");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrix-m13", "6.4")]
    [SpecFact]
    public void Matrix_attribute_setters_alias_and_clear_is2D_for_good()
    {
        Run(Throws + """
            var m = new DOMMatrix();
            m.a = 5;
            m.f = 7;
            var afterAliases = [m.m11, m.m42, m.is2D].join(',');
            m.m13 = -0;
            var afterZero = m.is2D;
            m.m33 = 2;
            var after3D = m.is2D;
            m.m33 = 1;
            var ro = new DOMMatrixReadOnly();
            ro.a = 3;
            result = [afterAliases, afterZero, after3D, m.is2D, ro.a, m.isIdentity, new DOMMatrix([1, -0, 0, 1, 0, 0]).isIdentity].join('|');
            """).Should().Be("5,7,true|true|false|false|1|false|true");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#immutable-transformation-methods", "6.5")]
    [SpecFact]
    public void Immutable_methods_return_a_new_DOMMatrix_and_keep_the_original()
    {
        Run(Throws + """
            var m = new DOMMatrixReadOnly([2, 0, 0, 2, 10, 10]);
            var t = m.translate(1, 2);
            result = [
                t instanceof DOMMatrix, m2d(t), m2d(m), m.translate(0, 0, 1).is2D,
                m2d(new DOMMatrix().scale(2)), m2d(new DOMMatrix().scale(2, 3)), new DOMMatrix().scale(1, 1, 2).is2D,
                m2d(new DOMMatrix().scale(2, 2, 1, 10, 10)), m2d(new DOMMatrix().scaleNonUniform(2)),
                m2d(new DOMMatrix().scale3d(2)), new DOMMatrix().scale3d(2).m33, new DOMMatrix().scale3d(2).is2D,
                near(new DOMMatrix().rotate(90), [0, 1, -1, 0, 0, 0]), new DOMMatrix().rotate(90).is2D,
                new DOMMatrix().rotate(0, 90).is2D, near(new DOMMatrix().rotateFromVector(0, 1), [0, 1, -1, 0, 0, 0]),
                m2d(new DOMMatrix().rotateFromVector(-0, -0)),
                near(new DOMMatrix().rotateAxisAngle(0, 0, 1, 90), [0, 1, -1, 0, 0, 0]),
                new DOMMatrix().rotateAxisAngle(0, 0, 1, 90).is2D, new DOMMatrix().rotateAxisAngle(1, 0, 0, 90).is2D,
                m2d(new DOMMatrix().rotateAxisAngle(0, 0, 0, 90)),
                near(new DOMMatrix().skewX(45), [1, 0, 1, 1, 0, 0]), near(new DOMMatrix().skewY(45), [1, 1, 0, 1, 0, 0]),
                m2d(m.flipX()), m2d(m.flipY()),
                m2d(new DOMMatrix([2, 0, 0, 2, 0, 0]).multiply({ e: 10 })),
                new DOMMatrix().multiply({ m33: 2 }).is2D,
            ].join('|');
            """).Should().Be(
                "true|2,0,0,2,12,14|2,0,0,2,10,10|false|2,0,0,2,0,0|2,0,0,3,0,0|false|2,0,0,2,-10,-10|2,0,0,1,0,0|" +
                "2,0,0,2,0,0|2|false|true|true|false|true|1,0,0,1,0,0|true|true|false|1,0,0,1,0,0|true|true|" +
                "-2,0,0,2,10,10|2,0,0,-2,10,10|2,0,0,2,20,0|false");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#mutable-transformation-methods", "6.6")]
    [SpecFact]
    public void Self_methods_change_and_return_the_same_matrix()
    {
        Run(Throws + """
            var m = new DOMMatrix([2, 0, 0, 2, 0, 0]);
            var same = m.translateSelf(5) === m;
            var pre = new DOMMatrix([2, 0, 0, 2, 0, 0]).preMultiplySelf({ e: 10 });
            var inv = new DOMMatrix([2, 0, 0, 2, 10, 10]);
            var invSame = inv.invertSelf() === inv;
            var singular = new DOMMatrix([0, 0, 0, 0, 0, 0]).inverse();
            var three = new DOMMatrix('translate3d(1px, 2px, 3px) scale3d(2, 4, 8)');
            var product = three.multiply(three.inverse());
            var set = new DOMMatrix();
            var setSame = set.setMatrixValue('translate3d(0, 0, 5px)') === set;
            var setWas3D = set.is2D;
            set.setMatrixValue('scale(2)');
            result = [
                same, m2d(m), m2d(pre), invSame, m2d(inv), inv.is2D, m2d(singular), singular.m33, singular.is2D,
                product.isIdentity, setSame, setWas3D, set.is2D, set.a,
                m.multiplySelf({ m13: 1 }).is2D,
                throws(function () { set.setMatrixValue('bogus'); }),
                throws(function () { set.multiplySelf({ c: 1, m21: 2 }); }),
            ].join('|');
            """).Should().Be("true|2,0,0,2,10,0|2,0,0,2,10,0|true|0.5,0,0,0.5,-5,-5|true|NaN,NaN,NaN,NaN,NaN,NaN|NaN|false|true|true|false|true|2|false|SyntaxError|TypeError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrixreadonly-fromfloat32array", "6.3")]
    [SpecFact]
    public void Float_arrays_round_trip_the_elements()
    {
        Run(Throws + """
            var f32 = new DOMMatrix([1.1, 0, 0, 1, 0, 0]).toFloat32Array();
            var f64 = new DOMMatrix([1, 2, 3, 4, 5, 6]).toFloat64Array();
            var three = DOMMatrixReadOnly.fromFloat64Array(new Float64Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 7, 8, 9, 1]));
            result = [
                f32 instanceof Float32Array, f32.length, f32[0] === Math.fround(1.1),
                f64 instanceof Float64Array, Array.prototype.join.call(f64, ','),
                m2d(DOMMatrix.fromFloat32Array(new Float32Array([1, 2, 3, 4, 5, 6]))),
                three.is2D, three.m43, three instanceof DOMMatrix,
                throws(function () { DOMMatrix.fromFloat32Array(new Float32Array(5)); }),
                throws(function () { DOMMatrix.fromFloat32Array(new Float64Array(6)); }),
                throws(function () { DOMMatrix.fromFloat64Array([1, 2, 3, 4, 5, 6]); }),
                throws(function () { DOMMatrix.fromFloat64Array(); }),
            ].join('|');
            """).Should().Be("true|16|true|true|1,2,0,0,3,4,0,0,0,0,1,0,5,6,0,1|1,2,3,4,5,6|false|9|false|TypeError|TypeError|TypeError|TypeError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dommatrixreadonly-stringification-behavior", "6.5")]
    [SpecFact]
    public void Stringifier_prints_numbers_as_ECMAScript_ToString()
    {
        Run(Throws + """
            var values = [0.1, 1e21, 1e-7, -0, 5e-324, 123456789.125];
            var expected = 'matrix(' + values.map(String).join(', ') + ')';
            var three = new DOMMatrix([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 2.5, 1]);
            result = [
                String(new DOMMatrix(values)) === expected, String(new DOMMatrix(values)),
                String(three), String(new DOMMatrix()),
                throws(function () { String(new DOMMatrix([NaN, 0, 0, 1, 0, 0])); }),
                throws(function () { new DOMMatrix([1, 0, 0, 1, Infinity, 0]).toString(); }),
            ].join('|');
            """).Should().Be(
                "true|matrix(0.1, 1e+21, 1e-7, 0, 5e-324, 123456789.125)|matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 2.5, 1)|" +
                "matrix(1, 0, 0, 1, 0, 0)|InvalidStateError|InvalidStateError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrixreadonly-tojson", "6")]
    [SpecFact]
    public void Matrix_toJSON_lists_every_attribute()
    {
        Run("""
            var json = new DOMMatrix([1, 2, 3, 4, 5, 6]).toJSON();
            result = [Object.keys(json).join(','), json.m21, json.is2D, json.isIdentity].join('|');
            """).Should().Be("a,b,c,d,e,f,m11,m12,m13,m14,m21,m22,m23,m24,m31,m32,m33,m34,m41,m42,m43,m44,is2D,isIdentity|3|true|false");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#structured-serialization", "7")]
    [SpecFact]
    public void StructuredClone_copies_geometry_objects_with_their_interface()
    {
        Run(Throws + """
            var p = structuredClone(new DOMPoint(1, 2, 3, 4));
            var pro = structuredClone(new DOMPointReadOnly(5));
            var r = structuredClone(new DOMRect(1, 2, 3, 4));
            var rro = structuredClone(new DOMRectReadOnly(1, 2, 3, 4));
            var q = new DOMQuad({ x: 1 }, { x: 2 }, { x: 3 }, { x: 4 });
            var pair = structuredClone([q, q.p1]);
            var flat = new DOMMatrix();
            flat.m13 = -0;
            var flatCopy = structuredClone(flat);
            var deep = structuredClone(new DOMMatrix([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]));
            var ro = structuredClone(new DOMMatrixReadOnly([1, 2, 3, 4, 5, 6]));
            result = [
                p instanceof DOMPoint, point(p), pro instanceof DOMPoint, pro instanceof DOMPointReadOnly, point(pro),
                r instanceof DOMRect, r.width, rro instanceof DOMRect, rro.height,
                pair[0] instanceof DOMQuad, pair[0].p1 === pair[1], pair[0] !== q, point(pair[0].p4),
                flatCopy.is2D, Object.is(flatCopy.m13, 0), deep.is2D, deep.m43,
                ro instanceof DOMMatrix, ro instanceof DOMMatrixReadOnly, m2d(ro),
                throws(function () { structuredClone(document.documentElement.getClientRects()); }),
            ].join('|');
            """).Should().Be("true|1,2,3,4|false|true|5,0,0,1|true|3|false|4|true|true|true|4,0,0,1|true|true|false|15|false|true|1,2,3,4,5,6|DataCloneError");
    }

    [Spec("geometry", "https://drafts.csswg.org/geometry/#dom-dommatrix", "6")]
    [SpecFact]
    public void Legacy_aliases_keep_page_changes_after_rect_results()
    {
        Run("""
            window.SVGPoint = 1;
            delete window.SVGRect;
            document.documentElement.getBoundingClientRect();
            result = [window.SVGPoint, 'SVGRect' in window, SVGMatrix === DOMMatrix].join('|');
            """).Should().Be("1|false|true");
    }
}
