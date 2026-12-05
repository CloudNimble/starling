// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class ElementArgumentBrandTests
{
    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#js-interface", "3.2.21")]
    public void An_element_argument_must_implement_the_named_element_interface()
    {
        var doc = new Document();
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("https://example.com/"), default);
        var realm = runtime.Realm;
        var div = doc.CreateElement("div");
        var math = doc.CreateElementNS("http://www.w3.org/1998/Math/MathML", "math");
        JsValue[] args = [JsValue.Object(DomWrappers.Wrap(realm, div)), JsValue.Object(DomWrappers.Wrap(realm, math))];

        IdlMarshal.RequireInterface<Element>(realm, args, 0, "op", "HTMLElement", 1).Should().BeSameAs(div);
        IdlMarshal.NullableInterface<Element>(realm, args, 1, "op", "MathMLElement").Should().BeSameAs(math);
        var anchor = () => IdlMarshal.RequireInterface<Element>(realm, args, 0, "op", "HTMLAnchorElement", 1);
        var notMath = () => IdlMarshal.NullableInterface<Element>(realm, args, 0, "op", "MathMLElement");
        var notHtml = () => IdlMarshal.ToInterface<Element>(realm, args[1], "HTMLElement");

        anchor.Should().Throw<JsThrow>();
        notMath.Should().Throw<JsThrow>();
        notHtml.Should().Throw<JsThrow>();
    }
}
