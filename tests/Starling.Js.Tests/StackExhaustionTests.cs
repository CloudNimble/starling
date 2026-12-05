// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Js.Tests;

[TestClass]
public sealed class StackExhaustionTests
{
    [TestMethod]
    public void A_native_function_that_runs_out_of_stack_throws_the_same_RangeError_as_script_recursion()
    {
        var runtime = new JsRuntime();
        runtime.RegisterGlobal("exhausted", _ => throw new InsufficientExecutionStackException());

        Run(runtime, """
            var native, script;
            try { exhausted(); } catch (e) { native = e; }
            try { (function f() { f(); })(); } catch (e) { script = e; }
            globalThis.result = [native instanceof RangeError, native.message === script.message, script instanceof RangeError].join();
            """);

        runtime.GetGlobal("result").AsString.Should().Be("true,true,true");
    }

    private static void Run(JsRuntime runtime, string source) =>
        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser(source).ParseProgram()));
}
