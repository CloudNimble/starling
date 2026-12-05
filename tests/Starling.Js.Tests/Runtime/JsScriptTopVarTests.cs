using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;
namespace Starling.Js.Tests.Runtime;

/// <summary>
/// gap:script-top-var-not-global — pins §16.1.7 ScriptEvaluation semantics
/// for top-level <c>var</c> declarations: they install configurable
/// (writable=true, enumerable=true, configurable=false) own data properties
/// on the global object, so nested functions and host code see the same
/// binding by name through <see cref="Opcode.LoadGlobal"/> /
/// <see cref="Opcode.StoreGlobal"/>.
/// </summary>
[TestClass]
public class JsScriptTopVarTests
{
    [TestMethod]
    public void Nested_function_reads_script_top_var()
    {
        // The pin from the gap row.
        Eval("var x = 1; function read() { return x } read()")
            .AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Nested_function_writes_back_to_script_top_var()
    {
        Eval("var x = 1; function write() { x = 5 } write(); x")
            .AsNumber.Should().Be(5);
    }

    [TestMethod]
    public void Var_creates_own_property_on_global_object()
    {
        Eval("var x = 1; globalThis.x").AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Var_redeclaration_does_not_reset_value()
    {
        // §9.1.1.4.16 CreateGlobalVarBinding is idempotent: the second
        // `var x` declarator must NOT clobber the initialized value.
        Eval("var x = 1; var x; x").AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Var_redeclaration_with_init_uses_second_value()
    {
        Eval("var x = 1; var x = 2; x").AsNumber.Should().Be(2);
        Eval("var x = 1; var x = 2; globalThis.x").AsNumber.Should().Be(2);
    }

    [TestMethod]
    public void Var_without_init_seeds_undefined_as_global_property()
    {
        // `var x` (no init) must still create the global property — checked
        // via the `in` operator so we don't depend on hasOwnProperty.
        Eval("var x; 'x' in globalThis").AsBool.Should().BeTrue();
        Eval("var x; typeof x").AsString.Should().Be("undefined");
    }

    [TestMethod]
    public void Function_decl_hoist_wins_over_later_var_redeclaration()
    {
        // §9.1.1.4 hoisting order: function declarations are installed
        // first, then `var` declarators run — but a bare `var f;` without
        // an initializer must NOT overwrite the function value, because
        // CreateGlobalVarBinding skips a name that already binds.
        Eval("function f() { return 1 } var f; typeof f")
            .AsString.Should().Be("function");
        Eval("function f() { return 1 } var f; f()")
            .AsNumber.Should().Be(1);
    }

    [TestMethod]
    public void Var_inside_function_stays_local_regression()
    {
        // Regression for the closure-write-back agent's work: function-
        // local `var x` must NOT leak to the global object.
        Eval(@"
            var x = 1;
            function f() { var x = 2; return x }
            var inner = f();
            var outer = x;
            inner * 10 + outer;
        ").AsNumber.Should().Be(21);
        Eval(@"
            function f() { var hidden = 7; return hidden }
            f();
            typeof hidden;
        ").AsString.Should().Be("undefined");
    }

    [TestMethod]
    public void Closure_increments_script_top_var_via_global()
    {
        // Regression for closure-write-back at script top: a nested
        // function's `x++` must observe and mutate the same global
        // binding the outer code sees.
        Eval(@"
            var x = 0;
            function inc() { x++ }
            inc(); inc();
            x;
        ").AsNumber.Should().Be(2);
    }

    [TestMethod]
    public void Compound_assignment_at_script_top_goes_through_global()
    {
        Eval("var x = 1; x += 10; x").AsNumber.Should().Be(11);
        Eval("var x = 1; x += 10; globalThis.x").AsNumber.Should().Be(11);
    }

    [TestMethod]
    public void Postfix_increment_at_script_top_yields_old_returns_new()
    {
        Eval("var x = 5; var y = x++; y * 100 + x").AsNumber.Should().Be(506);
    }

    [TestMethod]
    public void Var_inside_nested_block_at_script_top_still_becomes_global()
    {
        // `var` is function-scoped, not block-scoped — so a `var` inside a
        // block at the top level still creates a global property.
        Eval("{ var inner = 42 } globalThis.inner").AsNumber.Should().Be(42);
    }

    [TestMethod]
    public void Bare_assignment_then_var_keeps_assigned_value()
    {
        // A bare `x = 5` (LooseGlobalStore) at script top creates an own
        // property; a later `var x;` declarator must not reset it.
        Eval("x = 5; var x; x").AsNumber.Should().Be(5);
    }

    // ------------------------------------------- Cached global bindings
    // Each script reads or writes the binding from the same sites a few times
    // before it changes, so a cached resolution that misses the change fails.

    [Spec("ecma262", "https://tc39.es/ecma262/#sec-getvalue", "6.2.5.5 GetValue")]
    [SpecFact]
    public void Read_after_the_global_is_deleted_throws_until_it_is_recreated()
    {
        Eval("""
            var x = 1, log = [];
            for (var i = 0; i < 8; i++) {
                if (i === 3) { delete globalThis.x; }
                if (i === 6) { x = 'again'; }
                try { log.push(x); } catch (e) { log.push(e.constructor.name); }
            }
            log.join()
            """).AsString.Should().Be("1,1,1,ReferenceError,ReferenceError,ReferenceError,again,again");
    }

    [Spec("ecma262", "https://tc39.es/ecma262/#sec-ordinarysetwithowndescriptor", "10.1.9.2 OrdinarySetWithOwnDescriptor")]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-putvalue", "6.2.5.6 PutValue")]
    [SpecFact]
    public void Write_after_the_global_becomes_read_only_throws_in_strict_code_and_is_ignored_in_sloppy_code()
    {
        Eval("""
            var x = 0, log = [];
            function strictWrite(v) { 'use strict'; x = v; }
            function strictIncrement() { 'use strict'; x++; }
            function attempt(f, v) { try { f(v); return 'ok'; } catch (e) { return e.constructor.name; } }
            for (var i = 0; i < 6; i++) {
                if (i === 3) { Object.defineProperty(globalThis, 'x', { writable: false }); }
                log.push(attempt(strictWrite, 10 * i), attempt(strictIncrement));
                x = 100 + i;
                log.push(x);
            }
            log.join()
            """).AsString.Should().Be(
            "ok,ok,100,ok,ok,101,ok,ok,102,TypeError,TypeError,102,TypeError,TypeError,102,TypeError,TypeError,102");
    }

    [Spec("ecma262", "https://tc39.es/ecma262/#sec-ordinaryget", "10.1.8.1 OrdinaryGet")]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-ordinarysetwithowndescriptor", "10.1.9.2 OrdinarySetWithOwnDescriptor")]
    [SpecFact]
    public void Global_redefined_as_an_accessor_calls_its_getter_and_setter_until_it_is_data_again()
    {
        Eval("""
            var x = 1, log = [], calls = 0;
            for (var i = 0; i < 8; i++) {
                if (i === 3) {
                    Object.defineProperty(globalThis, 'x', {
                        get: function () { calls++; return 'get' + calls; },
                        set: function (v) { log.push('set' + v); },
                    });
                }
                if (i === 6) { Object.defineProperty(globalThis, 'x', { value: 'data', writable: true }); }
                log.push(x);
                x = i;
            }
            log.join() + '|' + calls
            """).AsString.Should().Be("1,0,1,get1,set3,get2,set4,get3,set5,data,6|3");
    }

    [Spec("ecma262", "https://tc39.es/ecma262/#sec-globaldeclarationinstantiation", "16.1.7 GlobalDeclarationInstantiation")]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-global-environment-records-getbindingvalue-n-s", "9.1.1.4.6 GetBindingValue")]
    [SpecFact]
    public void Later_script_let_shadows_a_configurable_global_for_earlier_functions()
    {
        var rt = new JsRuntime();
        RunScript(rt, """
            globalThis.x = 'property';
            function readX() { return x; }
            function writeX(v) { x = v; }
            var before = [];
            for (var i = 0; i < 3; i++) { writeX('property' + i); before.push(readX()); }
            """);
        RunScript(rt, "let x = 'lexical';");
        RunScript(rt, """
            var after = [];
            for (var j = 0; j < 3; j++) { after.push(readX()); writeX('lexical' + j); }
            var result = before.join() + '|' + after.join() + '|' + globalThis.x + '|' + x;
            """);

        rt.GetGlobal("result").AsString.Should().Be(
            "property0,property1,property2|lexical,lexical0,lexical1|property2|lexical2");
    }

    [Spec("ecma262", "https://tc39.es/ecma262/#sec-declarative-environment-records-getbindingvalue-n-s", "9.1.1.1.6 GetBindingValue")]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-declarative-environment-records-setmutablebinding-n-v-s", "9.1.1.1.5 SetMutableBinding")]
    [SpecFact]
    public void Global_lexicals_keep_their_TDZ_and_const_checks_on_repeated_access()
    {
        var rt = new JsRuntime();
        RunScript(rt, """
            function readY() { return y; }
            function writeY(v) { y = v; return y; }
            function writeK(v) { k = v; return k; }
            function attempt(f, v) { try { return String(f(v)); } catch (e) { return e.constructor.name; } }
            """);
        RunScript(rt, """
            var log = [];
            for (var i = 0; i < 3; i++) { log.push(attempt(readY), attempt(writeY, i)); }
            let y = 'ready';
            const k = 1;
            for (var i = 0; i < 3; i++) { log.push(attempt(readY), attempt(writeY, i), attempt(writeK, i)); }
            var result = log.join() + '|' + k;
            """);

        rt.GetGlobal("result").AsString.Should().Be(
            "ReferenceError,ReferenceError,ReferenceError,ReferenceError,ReferenceError,ReferenceError,"
            + "ready,0,TypeError,0,1,TypeError,1,2,TypeError|1");
    }

    [TestMethod]
    public void Chunk_run_on_two_runtimes_uses_each_runtime_global_object()
    {
        var chunk = JsCompiler.Compile(new JsParser("""
            var out = '';
            for (var i = 0; i < 4; i++) { out += marker; }
            """).ParseProgram());
        var first = new JsRuntime();
        first.SetGlobal("marker", JsValue.String("a"));
        var second = new JsRuntime();
        second.SetGlobal("marker", JsValue.String("b"));

        new JsVm(first).Run(chunk);
        new JsVm(second).Run(chunk);
        first.SetGlobal("marker", JsValue.String("c"));
        new JsVm(first).Run(chunk);

        first.GetGlobal("out").AsString.Should().Be("cccc");
        second.GetGlobal("out").AsString.Should().Be("bbbb");
    }

    [TestMethod]
    public void Lazy_intrinsic_read_from_a_repeated_site_is_the_installed_constructor()
    {
        Eval("""
            var log = [];
            for (var i = 0; i < 6; i++) {
                if (i === 4) { delete globalThis.Map; }
                log.push(typeof Map === 'function' ? new Map([['k', i]]).get('k') : typeof Map);
            }
            log.join()
            """).AsString.Should().Be("0,1,2,3,undefined,undefined");
    }

    [Spec("ecma262", "https://tc39.es/ecma262/#sec-evaldeclarationinstantiation", "19.2.1.3 EvalDeclarationInstantiation")]
    [SpecFact]
    public void Eval_var_shadows_the_global_for_later_reads_and_writes_in_its_function()
    {
        Eval("""
            var g = 'global';
            function f() {
                var log = [];
                for (var i = 0; i < 6; i++) {
                    if (i === 3) { eval('var g = "eval"'); }
                    log.push(g);
                    g += i;
                }
                return log.join();
            }
            f() + '|' + g
            """).AsString.Should().Be("global,global0,global01,eval,eval3,eval34|global012");
    }

    // ----------------------------------------------------- Helpers

    private static JsValue Eval(string src)
    {
        var program = new JsParser(src).ParseProgram();
        var chunk = JsCompiler.CompileForEval(program);
        return new JsVm(new JsRuntime()).Run(chunk);
    }

    private static void RunScript(JsRuntime rt, string src)
        => new JsVm(rt).Run(JsCompiler.Compile(new JsParser(src).ParseProgram()));
}
