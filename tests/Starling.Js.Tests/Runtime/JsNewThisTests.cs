using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;
namespace Starling.Js.Tests.Runtime;

[TestClass]
public class JsNewThisTests
{
    [TestMethod]
    public void This_at_classic_script_top_level_is_the_global_object()
        // §16.1.7 GlobalDeclarationInstantiation / §9.4.1: a classic script's (and
        // global sloppy eval's) top-level `this` is the global object. (Only ES
        // *modules* have top-level `this` === undefined, and they evaluate via a
        // different path.) UMD wrappers `}(this, …)` depend on this.
        => Eval("this === globalThis;").AsBool.Should().BeTrue();

    [TestMethod]
    public void This_inside_plain_function_call_is_the_global_object()
    {
        // Sloppy-mode OrdinaryCallBindThis (§10.2.1.2) — nullish this becomes the
        // global object, not undefined (Starling has no strict mode yet).
        Eval(@"
            function f() { return typeof this; }
            f();
        ").AsString.Should().Be("object");
    }

    [TestMethod]
    public void Constructor_binds_this_to_a_fresh_object()
    {
        // Without an explicit return, new returns the freshly-allocated `this`.
        var r = Eval(@"
            function Point(x, y) { this.x = x; this.y = y; }
            var p = new Point(3, 4);
            p.x + p.y;
        ");
        r.AsNumber.Should().Be(7);
    }

    [TestMethod]
    public void Constructor_returns_this_when_body_has_no_return()
    {
        var r = Eval(@"
            function C() { this.tag = 'created'; }
            new C();
        ");
        r.IsObject.Should().BeTrue();
        r.AsObject.Get("tag").AsString.Should().Be("created");
    }

    [TestMethod]
    public void Constructor_with_explicit_object_return_uses_that_object()
    {
        var r = Eval(@"
            function Factory() {
                this.shouldBeIgnored = 1;
                return { custom: 42 };
            }
            var x = new Factory();
            x.custom;
        ");
        r.AsNumber.Should().Be(42);
    }

    [TestMethod]
    public void Constructor_with_explicit_non_object_return_uses_this()
    {
        // §13.3.5.1: if the return value isn't an object, ignore it and
        // use `this`. So `return 42` from a constructor falls back to `this`.
        var r = Eval(@"
            function C() { this.kept = 'yes'; return 42; }
            var x = new C();
            x.kept;
        ");
        r.AsString.Should().Be("yes");
    }

    [TestMethod]
    public void Multi_arg_constructor()
    {
        var r = Eval(@"
            function Pixel(r, g, b, a) {
                this.r = r; this.g = g; this.b = b; this.a = a;
            }
            var p = new Pixel(255, 128, 64, 200);
            p.r + p.g + p.b + p.a;
        ");
        r.AsNumber.Should().Be(255 + 128 + 64 + 200);
    }

    [TestMethod]
    public void This_field_read_via_dot_works_after_assignment()
    {
        Eval(@"
            function C() {
                this.x = 1;
                this.y = this.x + 10;
            }
            var c = new C();
            c.y;
        ").AsNumber.Should().Be(11);
    }

    [TestMethod]
    public void Calling_non_constructor_with_new_throws()
    {
        var act = () => Eval("new 5();");
        act.Should().Throw<JsThrow>();
    }

    [TestMethod]
    public void Computed_property_via_this_bracket_syntax()
    {
        Eval(@"
            function C() {
                var key = 'dynamic';
                this[key] = 99;
            }
            var c = new C();
            c.dynamic;
        ").AsNumber.Should().Be(99);
    }

    [TestMethod]
    [Spec("ecma262", "https://tc39.es/ecma262/2026/#sec-arrow-function-definitions-runtime-semantics-evaluation", "15.3.4 Runtime Semantics: InstantiateArrowFunctionExpression")]
    public void New_on_arrow_function_throws_TypeError()
        // Arrow evaluation never calls MakeConstructor, so an arrow has no
        // [[Construct]]: `new` and a Reflect.construct newTarget reject it.
        => Eval("""
            var r = [];
            try { new (() => {}); r.push('no throw'); } catch (e) { r.push(e.constructor.name); }
            try { var A = async () => {}; new A(); r.push('no throw'); } catch (e) { r.push(e.constructor.name); }
            try { Reflect.construct(function () {}, [], () => {}); r.push('no throw'); } catch (e) { r.push(e.constructor.name); }
            r.join();
            """).AsString.Should().Be("TypeError,TypeError,TypeError");

    [TestMethod]
    [Spec("ecma262", "https://tc39.es/ecma262/2026/#sec-ordinarycallbindthis", "10.2.1.2 OrdinaryCallBindThis")]
    public void Top_level_arrow_this_ignores_thisArg()
        // A lexical-this function ignores the thisArgument of a call, also when
        // the arrow is created at script or eval top level.
        => Eval("""
            var top = this;
            var usurper = {};
            var seen = [];
            [1].forEach(v => { seen.push(this === top); }, usurper);
            seen.push((() => this).call(usurper) === top);
            seen.push(eval('(() => this)').call(usurper) === top);
            seen.join();
            """).AsString.Should().Be("true,true,true");

    [TestMethod]
    [Spec("ecma262", "https://tc39.es/ecma262/2026/#sec-ordinarycallbindthis", "10.2.1.2 OrdinaryCallBindThis")]
    public void Arrow_this_inside_any_expression_kind_is_the_enclosing_this()
    {
        // Each arrow's only `this` sits inside one expression kind. The arrow
        // must read the method's `this` wherever that `this` is nested.
        var runtime = new JsRuntime();
        // One method per case: any arrow that captures `this` makes the whole
        // method bind it, which would hide a miss in a sibling arrow.
        Run(runtime, """
            var r = [];
            var specReceiver;
            class C {
                #p = 1;
                get spec() { specReceiver = this; return 'data:text/javascript,'; }
                await() { return (async () => await this)(); }
                yield() { return (() => (function* (s) { yield s; })(this).next().value)(); }
                privateIn() { return (() => #p in this)(); }
                import() { try { (() => import(this.spec))(); } catch (e) { } return specReceiver; }
                arrayPattern() { return (() => { var a; [a = this] = []; return a; })(); }
                objectPattern() { return (() => { var a; ({ a = this } = {}); return a; })(); }
                declarationPattern() { return (() => { const { a = this } = {}; return a; })(); }
                catchPattern() { return (() => { try { throw {}; } catch ({ a = this }) { return a; } })(); }
                forOfPattern() { return (() => { for (const [a = this] of [[]]) { return a; } })(); }
                paramObjectPattern() { return (({ a = this } = {}) => a)(); }
                paramArrayPattern() { return (([a = this] = []) => a)(); }
                computedClassKey() { return (() => typeof class { [this.key]() {} }.prototype.k)(); }
            }
            C.prototype.key = 'k';
            var c = new C();
            var show = function (v) { return v === c ? 'this' : String(v); };
            ['await', 'yield', 'privateIn', 'import', 'arrayPattern', 'objectPattern', 'declarationPattern', 'catchPattern',
                'forOfPattern', 'paramObjectPattern', 'paramArrayPattern', 'computedClassKey'].forEach(function (name) {
                try {
                    var v = c[name]();
                    if (v instanceof Promise) {
                        v.then(function (x) { r.push(name + ':' + show(x)); }, function (e) { r.push(name + ':' + e.name); });
                    } else {
                        r.push(name + ':' + show(v));
                    }
                } catch (e) {
                    r.push(name + ':' + e.name);
                }
            });
            """);

        Run(runtime, "r.sort().join();").AsString.Should().Be(
            "arrayPattern:this,await:this,catchPattern:this,computedClassKey:function,declarationPattern:this,"
            + "forOfPattern:this,import:this,objectPattern:this,paramArrayPattern:this,paramObjectPattern:this,"
            + "privateIn:true,yield:this");
    }

    [TestMethod]
    [Spec("ecma262", "https://tc39.es/ecma262/2026/#sec-ordinarycallbindthis", "10.2.1.2 OrdinaryCallBindThis")]
    public void Arrow_nested_in_any_expression_kind_reads_the_enclosing_this()
    {
        // The arrow itself sits inside one expression kind of the method body,
        // so the method must still give the arrow its `this`.
        var runtime = new JsRuntime();
        Run(runtime, """
            var r = [];
            var t = (name, f) => { try { r.push(name + ':' + f()); } catch (e) { r.push(name + ':' + e.name); } };
            var specReceiver;
            class C {
                #p = 1;
                get spec() { specReceiver = this; return 'data:text/javascript,'; }
                async viaAwait() { return await (() => this)() === this; }
                *viaYield() { yield (() => this)(); }
                viaPrivateIn() { return #p in (() => this)(); }
                viaImport() { try { import((() => this)().spec); } catch (e) { } return specReceiver === this; }
                viaArrayPattern() { var a; [a = (() => this)()] = []; return a === this; }
                viaObjectPattern() { var a; ({ a = (() => this)() } = {}); return a === this; }
                viaDeclarationPattern() { const { a = (() => this)() } = {}; return a === this; }
                viaCatchPattern() { try { throw {}; } catch ({ a = (() => this)() }) { return a === this; } }
                viaParamDefault(a = (() => this)()) { return a === this; }
                viaParamPattern({ a = (() => this)() } = {}) { return a === this; }
                viaComputedClassKey() { return typeof class { [(() => this)().key]() {} }.prototype.k; }
            }
            C.prototype.key = 'k';
            var c = new C();
            c.viaAwait().then(v => r.push('await:' + v), e => r.push('await:' + e.name));
            t('yield', () => c.viaYield().next().value === c);
            t('private-in', () => c.viaPrivateIn());
            t('import', () => c.viaImport());
            t('array-pattern', () => c.viaArrayPattern());
            t('object-pattern', () => c.viaObjectPattern());
            t('declaration-pattern', () => c.viaDeclarationPattern());
            t('catch-pattern', () => c.viaCatchPattern());
            t('param-default', () => c.viaParamDefault());
            t('param-pattern', () => c.viaParamPattern());
            t('computed-class-key', () => c.viaComputedClassKey());
            """);

        Run(runtime, "r.sort().join();").AsString.Should().Be(
            "array-pattern:true,await:true,catch-pattern:true,computed-class-key:function,declaration-pattern:true,"
            + "import:true,object-pattern:true,param-default:true,param-pattern:true,private-in:true,yield:true");
    }

    private static JsValue Run(JsRuntime runtime, string src)
        => new JsVm(runtime).Run(JsCompiler.CompileForEval(new JsParser(src).ParseProgram()));

    private static JsValue Eval(string src)
    {
        var program = new JsParser(src).ParseProgram();
        var chunk = JsCompiler.CompileForEval(program);
        return new JsVm(new JsRuntime()).Run(chunk);
    }
}
