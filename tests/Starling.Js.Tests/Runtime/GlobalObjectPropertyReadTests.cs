// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Js.Tests.Runtime;

/// <summary>Named reads of properties of the global object, such as
/// <c>globalThis.x</c>, and reads of an accessor whose native getter holds its
/// result. Each read runs in a loop long enough to compile, and each reads
/// again after the property or the held result changes.</summary>
[TestClass]
public sealed class GlobalObjectPropertyReadTests
{
    private static string Run(JsRuntime runtime, string script)
    {
        new JsVm(runtime).Run(JsCompiler.Compile(new JsParser(script).ParseProgram()));
        return JsValue.ToStringValue(runtime.GetGlobal("result"));
    }

    [TestMethod]
    public void A_global_object_property_read_follows_writes_deletes_and_lexical_bindings()
    {
        Run(new JsRuntime(), """
            var data = 1;
            function readData() { var seen = []; for (var i = 0; i < 3000; i++) { if (i === 1500) { data = 2; } if (seen.indexOf(globalThis.data) < 0) { seen.push(globalThis.data); } } return seen.join('/'); }
            function readDeleted() { var seen = []; for (var i = 0; i < 3000; i++) { if (i === 1500) { delete globalThis.gone; } if (seen.indexOf(globalThis.gone) < 0) { seen.push(globalThis.gone); } } return seen.join('/'); }
            Object.defineProperty(globalThis, 'acc', { get: function () { return this === globalThis; }, configurable: true });
            function readAccessor() { var x; for (var i = 0; i < 3000; i++) { x = globalThis.acc; } return x; }
            globalThis.gone = 'here';
            result = [readData(), readDeleted(), readAccessor()].join('|');
            """).Should().Be("1/2|here/|true");
    }

    [TestMethod]
    public void A_global_lexical_binding_does_not_change_the_property_of_its_name()
    {
        var runtime = new JsRuntime();
        Run(runtime, "globalThis.shadowed = 'property'; function first() { return globalThis.shadowed; } first();");
        Run(runtime, "let shadowed = 'lexical';");

        Run(runtime, """
            function both() { var x; for (var i = 0; i < 3000; i++) { x = shadowed + ',' + globalThis.shadowed; } return x; }
            result = both() + '|' + first();
            """).Should().Be("lexical,property|property");
    }

    [TestMethod]
    public void A_held_getter_result_is_read_until_the_host_clears_it()
    {
        var runtime = new JsRuntime();
        var realm = runtime.Realm;
        var held = new JsGetterValue();
        var current = realm.NewObjectWithProto(realm.ObjectPrototype);
        JsValue GetThing(JsValue thisValue, JsValue[] args)
        {
            held.Hold(current);
            return JsValue.Object(current);
        }

        var getter = new JsNativeFunction(realm, "get thing", 0, GetThing, isConstructor: false) { Result = held };
        realm.GlobalObject.DefineOwnProperty("thing", PropertyDescriptor.Accessor(getter, null, enumerable: true, configurable: false));
        runtime.SetGlobal("swap", JsValue.Object(new JsNativeFunction(realm, "swap", 0, (_, _) =>
        {
            current = realm.NewObjectWithProto(realm.ObjectPrototype);
            current.Set("n", JsValue.Number(2));
            held.Clear();
            return JsValue.Undefined;
        }, isConstructor: false)));

        Run(runtime, """
            thing.n = 1;
            function read() {
              var seen = [];
              for (var i = 0; i < 20000; i++) {
                if (i === 10000) { swap(); }
                var now = [thing.n, globalThis.thing.n, Reflect.get(globalThis, 'thing').n].join();
                if (seen.indexOf(now) < 0) { seen.push(now); }
              }
              return seen.join('/');
            }
            result = read();
            """).Should().Be("1,1,1/2,2,2");
    }
}
