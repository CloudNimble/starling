// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.IdlGen.Emit;
using Starling.IdlGen.Merging;
using Starling.IdlGen.Parsing;

namespace Starling.IdlGen.Tests;

[TestClass]
public class InterfaceBindingsEmitterTests
{
    private const string Idl = """
        [Exposed=Window] interface EventTarget {};
        [Exposed=Window] interface Node : EventTarget {};
        [Exposed=Window] interface Document : Node { Marker createMarker(); };
        [Global=Window, Exposed=Window] interface Window : EventTarget { Marker? getMarker(); };
        [Exposed=Window] interface Unimplemented {};
        dictionary MarkerInit { required Node node; required unsigned long offset; };
        [Exposed=Window] interface Marker {
          constructor(MarkerInit init);
          const unsigned short KIND = 1;
          readonly attribute Node? node;
          readonly attribute unsigned long offset;
          undefined move(Node? node, optional unsigned long offset = 0);
          boolean matches((Unimplemented or DOMString) pattern, optional DOMString flags);
          sequence<Marker> split();
          undefined paint();
          stringifier;
        };
        """;

    private static readonly string[] EscapeHatches = ["Marker.split", "Window.getMarker"];
    private static readonly string[] NotImplemented = ["Marker.paint"];

    private static string Emit(out List<BoundMember> members, string[] escapeHatches, string[] notImplemented)
    {
        var config = new InterfaceBindingsConfig
        {
            Namespaces = ["Example.Dom"],
            Interfaces = [new("Marker", "MarkerImpl")],
            EventTargets = [new("Node", "Node"), new("Document", "Document")],
            Extensions = [new("Document", ["createMarker"]), new("Window", ["getMarker"])],
            AssociatedDocumentConstructors = ["Marker"],
            EscapeHatches = escapeHatches,
            NotImplemented = notImplemented,
        };
        return new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(Idl)]), config).Emit(out members);
    }

    [TestMethod]
    public void Generated_file_matches_committed_baseline()
    {
        // If this fails, run `dotnet run --project tools/Starling.IdlGen -- emit`
        // and review the diff before committing.
        string root = FindRepoRoot();
        string expected = File.ReadAllText(Path.Combine(root, "src", "Starling.Bindings", "Generated", "InterfaceBindings.g.cs"));
        string actual = Program.EmitInterfaceBindings(Path.Combine(root, "testdata", "webref", "idl"), root, out _);
        actual.ReplaceLineEndings("\n").Should().Be(expected.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void Typed_member_converts_its_arguments_and_calls_the_implementation_member()
    {
        string code = Emit(out _, EscapeHatches, NotImplemented);

        code.Should().Contain("using Example.Dom;");
        code.Should().Contain("IdlInterfaces.DefineConstructible<MarkerImpl>(realm, \"Marker\", null, 1, args =>");
        code.Should().Contain("return new MarkerImpl(WindowBinding.AssociatedDocument(realm), arg0);");
        code.Should().Contain("return new MarkerInit(Node: node, Offset: offset);");
        code.Should().Contain("IdlMarshal.Wrap(realm, IdlMarshal.Receiver<MarkerImpl>(realm, thisValue, \"Marker\", \"node\").Node));");
        code.Should().Contain("var arg0 = IdlMarshal.ToNullableInterface<Node>(realm, IdlMarshal.Argument(args, 0), \"Node\");");
        code.Should().Contain("var arg1 = value1.IsUndefined ? 0 : IdlMarshal.ToUnsignedLong(realm, value1);");
        code.Should().Contain("self.Move(arg0, arg1);");
        // No value converts to an interface with no implementation, so the union is a DOMString.
        code.Should().Contain("var arg0 = IdlMarshal.ToDomString(realm, IdlMarshal.Argument(args, 0));");
        code.Should().Contain("var arg1 = value1.IsUndefined ? null : IdlMarshal.ToDomString(realm, value1);");
        code.Should().Contain("return JsValue.Boolean(self.Matches(arg0, arg1));");
        code.Should().Contain("JsValue.String(IdlMarshal.Receiver<MarkerImpl>(realm, thisValue, \"Marker\", \"toString\").Stringify()));");
        code.Should().Contain("return IdlInterfaces.Wrap(realm, self.CreateMarker());");
        code.Should().NotContain("KIND", "DeclarativeMembersEmitter emits the constants");
    }

    [TestMethod]
    public void Each_member_has_one_kind_and_only_an_exposed_member_is_emitted()
    {
        string code = Emit(out var members, EscapeHatches, NotImplemented);

        BindingKind Kind(string iface, string member) =>
            members.Single(m => m.Interface == iface && m.Member == member).Kind;
        Kind("Marker", "constructor").Should().Be(BindingKind.Typed);
        Kind("Marker", "offset").Should().Be(BindingKind.Typed);
        Kind("Marker", "toString").Should().Be(BindingKind.Typed);
        Kind("Document", "createMarker").Should().Be(BindingKind.Typed);
        Kind("Marker", "split").Should().Be(BindingKind.EscapeHatch);
        Kind("Window", "getMarker").Should().Be(BindingKind.EscapeHatch);
        Kind("Marker", "paint").Should().Be(BindingKind.NotImplemented);
        members.Should().HaveCount(10);

        code.Should().Contain("private static partial JsValue MarkerSplit(JsRealm realm, MarkerImpl self, JsValue[] args);");
        // Window has no implementation type, so its escape hatch has no receiver.
        code.Should().Contain("private static partial JsValue WindowGetMarker(JsRealm realm, JsValue[] args);");
        code.Should().Contain("var prototype = realm.GlobalObject;");
        code.Should().NotContain("paint");
    }

    [TestMethod]
    public void A_member_with_no_conversion_that_no_list_names_fails()
    {
        var withoutSplit = () => Emit(out _, ["Window.getMarker"], NotImplemented);
        withoutSplit.Should().Throw<InvalidOperationException>().WithMessage("Marker.split:*");

        var withoutWindow = () => Emit(out _, ["Marker.split"], NotImplemented);
        withoutWindow.Should().Throw<InvalidOperationException>().WithMessage("Window.getMarker:*");
    }

    [TestMethod]
    public void A_list_entry_that_names_no_member_fails()
    {
        var act = () => Emit(out _, EscapeHatches, [.. NotImplemented, "Marker.gone"]);
        act.Should().Throw<InvalidOperationException>().WithMessage("Marker.gone:*");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Starling.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
