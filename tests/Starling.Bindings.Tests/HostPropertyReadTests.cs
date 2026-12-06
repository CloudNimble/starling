// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>A host that reads a property of a script object gets what script would read: an accessor runs its
/// getter with the object as <c>this</c>.</summary>
[TestClass]
public sealed class HostPropertyReadTests
{
    [SpecFact]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-ordinaryget", "10.1.8.1")]
    public void A_host_read_runs_accessors_on_the_object_and_its_prototypes()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        var element = doc.CreateElement("p");
        element.SetAttribute("id", "para");
        doc.AppendChild(html);
        html.AppendChild(body);
        body.AppendChild(element);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        var global = runtime.Realm.GlobalObject;
        global.Set("probe", JsValue.String("data"));

        var window = runtime.GetProperty(global, "window");
        var document = runtime.GetProperty(global, "document");
        var id = runtime.GetProperty(DomWrappers.Wrap(runtime.Realm, element), "id");
        var data = runtime.GetProperty(global, "probe");

        ReferenceEquals(window.AsObject, global).Should().BeTrue();
        ReferenceEquals(document.AsObject, DomWrappers.Wrap(runtime.Realm, doc)).Should().BeTrue();
        id.AsString.Should().Be("para");
        data.AsString.Should().Be("data");
    }
}
