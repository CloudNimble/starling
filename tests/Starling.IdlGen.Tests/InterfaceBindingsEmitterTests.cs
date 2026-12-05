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
          static boolean supports(DOMString key);
          stringifier;
        };
        [Exposed=Window] interface Label { readonly attribute Marker? marker; };
        """;

    private static readonly string[] EscapeHatches = ["Marker.split", "Window.getMarker"];
    private static readonly string[] NotImplemented = ["Marker.paint", "Marker.static.supports"];

    private static readonly InterfaceBindingsShared Shared = new()
    {
        Namespaces = ["Example.Dom"],
        EventTargets = [new("Node", "Node"), new("Document", "Document")],
    };

    // A group of its own: Marker takes and returns nothing from it, but
    // Label.marker returns a Marker of the other group.
    private static readonly InterfaceBindingsGroup Labels = new()
    {
        Name = "Label",
        Interfaces = [new("Label", "LabelImpl")],
        Extensions = [],
        AssociatedDocumentConstructors = [],
        EscapeHatches = [],
        NotImplemented = [],
    };

    private static InterfaceBindingsGroup Markers(string[] escapeHatches, string[] notImplemented) => new()
    {
        Name = "Marker",
        Interfaces = [new("Marker", "MarkerImpl")],
        Extensions = [new("Document", ["createMarker"]), new("Window", ["getMarker"])],
        AssociatedDocumentConstructors = ["Marker"],
        EscapeHatches = escapeHatches,
        NotImplemented = notImplemented,
    };

    private static string Emit(out List<BoundMember> members, string[] escapeHatches, string[] notImplemented)
    {
        var markers = Markers(escapeHatches, notImplemented);
        var config = new InterfaceBindingsConfig(Shared, [markers, Labels]);
        return new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(Idl)]), config, markers).Emit(out members);
    }

    [TestMethod]
    public void Generated_files_match_committed_baseline()
    {
        // If this fails, run `dotnet run --project tools/Starling.IdlGen -- emit`
        // and review the diff before committing.
        string root = FindRepoRoot();
        var files = Program.EmitInterfaceBindings(Path.Combine(root, "testdata", "webref", "idl"), root);
        files.Should().NotBeEmpty();
        foreach (var (fileName, actual, _) in files)
        {
            string expected = File.ReadAllText(Path.Combine(root, "src", "Starling.Bindings", "Generated", fileName));
            actual.ReplaceLineEndings("\n").Should().Be(expected.ReplaceLineEndings("\n"), fileName);
        }
    }

    [TestMethod]
    public void A_group_installs_one_class_and_uses_an_interface_of_another_group_as_a_type()
    {
        var config = new InterfaceBindingsConfig(Shared, [Markers(EscapeHatches, NotImplemented), Labels]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(Idl)]), config, Labels).Emit(out var members);

        code.Should().Contain("internal static partial class LabelBindings");
        code.Should().Contain("if (!IdlInterfaces.TryBeginGroup(realm, \"Label\"))");
        code.Should().Contain("IdlInterfaces.Wrap(realm, IdlMarshal.Receiver<LabelImpl>(realm, thisValue, \"Label\", \"marker\").Marker));");
        code.Should().NotContain("MarkerImpl", "the Marker group has its own class");
        members.Should().ContainSingle().Which.Should().Be(new BoundMember("Label", "marker", BindingKind.Typed));
    }

    [TestMethod]
    public void An_interface_in_two_groups_fails()
    {
        var act = () => new InterfaceBindingsConfig(Shared, [Labels, Labels with { Name = "Other" }]);
        act.Should().Throw<InvalidOperationException>().WithMessage("Label:*");
    }

    [TestMethod]
    public void Typed_member_converts_its_arguments_and_calls_the_implementation_member()
    {
        string code = Emit(out _, EscapeHatches, NotImplemented);

        code.Should().Contain("using Example.Dom;");
        code.Should().Contain("IdlInterfaces.DefineConstructible<MarkerImpl>(realm, \"Marker\", null, 1, args =>");
        code.Should().Contain("return () => new MarkerImpl(WindowBinding.AssociatedDocument(realm), arg0);");
        code.Should().Contain("return new MarkerInit(Node: node, Offset: offset);");
        code.Should().Contain("IdlMarshal.Wrap<Node>(realm, IdlMarshal.Receiver<MarkerImpl>(realm, thisValue, \"Marker\", \"node\").Node));");
        code.Should().Contain("var arg0 = IdlMarshal.ToNullableInterface<Node>(realm, IdlMarshal.Argument(args, 0), \"Node\");");
        code.Should().Contain("var arg1 = value1.IsUndefined ? unchecked((int)0) : IdlMarshal.ToUnsignedLong(realm, value1);");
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
        Kind("Marker", "static.supports").Should().Be(BindingKind.NotImplemented);
        members.Should().HaveCount(11);

        code.Should().Contain("private static partial JsValue MarkerSplit(JsRealm realm, MarkerImpl self, JsObject wrapper);");
        // Window has no implementation type, so its escape hatch has no receiver.
        code.Should().Contain("private static partial JsValue WindowGetMarker(JsRealm realm);");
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

    [TestMethod]
    public void Instance_members_keep_the_captured_receiver_and_only_the_selected_accessors()
    {
        const string idl = """
            interface Parent { attribute DOMString label; };
            interface Clock : Parent {
              readonly attribute double timeOrigin;
              double now();
              undefined reset();
            };
            """;
        var group = Labels with
        {
            Interfaces = [],
            InstanceMembers = [new("Clock", "ClockImpl", ["label", "timeOrigin", "now"]) { GetterOnly = ["label"] }],
        };
        var config = new InterfaceBindingsConfig(Shared, [group]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), config, group).Emit(out var members);

        members.Should().BeEquivalentTo(new[]
        {
            new BoundMember("Clock", "label", BindingKind.Typed),
            new BoundMember("Clock", "timeOrigin", BindingKind.Typed),
            new BoundMember("Clock", "now", BindingKind.Typed),
        });
        code.Should().Contain("InstallClock(JsRealm realm, JsObject prototype, ClockImpl implementation)");
        code.Should().Contain("IdlMarshal.WrapString(implementation.Label)");
        code.Should().Contain("var self = implementation;");
        code.Should().NotContain("IdlMarshal.Receiver");
        code.Should().NotContain("IdlInterfaces.Define");
        code.Should().NotContain("IdlInterfaces.Accessor");
        code.Should().NotContain("reset");
    }

    [TestMethod]
    public void Overloaded_escapes_register_once_and_static_omissions_do_not_hide_instance_members()
    {
        const string idl = """
            interface Example {
              static Example json(any data);
              DOMString json();
              undefined open(DOMString name);
              undefined open(DOMString name, boolean mode);
            };
            """;
        var group = Labels with
        {
            Interfaces = [new("Example", "ExampleImpl")],
            EscapeHatches = ["Example.open"],
            NotImplemented = ["Example.static.json"],
        };
        var config = new InterfaceBindingsConfig(Shared, [group]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), config, group).Emit(out var members);

        members.Should().BeEquivalentTo(new[]
        {
            new BoundMember("Example", "static.json", BindingKind.NotImplemented),
            new BoundMember("Example", "json", BindingKind.Typed),
            new BoundMember("Example", "open", BindingKind.EscapeHatch),
        });
        code.Should().Contain("return IdlMarshal.WrapString(self.Json());");
        code.Should().Contain("IdlInterfaces.Operation(realm, prototype, \"open\", 1,");
        code.Should().Contain("IdlMarshal.RequireArguments(realm, args, 1, \"Example\", \"open\");");
        code.Should().Contain("private static partial JsValue ExampleOpen(JsRealm realm, ExampleImpl self, JsValue[] args);");
    }

    [TestMethod]
    public void External_parent_fallback_is_explicit_and_other_dependencies_stay_required()
    {
        const string idl = "interface EventTarget {}; interface Request : EventTarget {};";
        var shared = Shared with { EventTargets = [new("EventTarget", "EventTarget")] };
        var group = Labels with
        {
            Interfaces = [new("Request", "RequestImpl") { AllowMissingParent = true }],
        };
        var model = IdlMerger.Merge([IdlParser.Parse(idl)]);
        string code = new InterfaceBindingsEmitter(model, new(shared, [group]), group).Emit(out _);
        code.Should().Contain("IdlInterfaces.OptionalParent(realm, \"EventTarget\")");

        group = group with { Interfaces = [new("Request", "RequestImpl")] };
        code = new InterfaceBindingsEmitter(model, new(shared, [group]), group).Emit(out _);
        code.Should().Contain("IdlInterfaces.Define<RequestImpl>(realm, \"Request\", \"EventTarget\")");
    }

    [TestMethod]
    public void Indexed_setters_floats_and_redeclared_attributes_bind()
    {
        const string idl = """
            interface Item { attribute float value; attribute unrestricted float raw; };
            interface ItemList {
              readonly attribute unsigned long length;
              getter Item getItem(unsigned long index);
              Item replaceItem(Item newItem, unsigned long index);
              setter undefined (unsigned long index, Item newItem);
            };
            interface mixin First { attribute DOMString href; };
            interface mixin Second { stringifier attribute DOMString href; };
            interface Link {};
            Link includes First;
            Link includes Second;
            """;
        var group = Labels with
        {
            Interfaces = [new("Item", "ItemImpl"), new("ItemList", "ItemListImpl"), new("Link", "LinkImpl")],
            Exotics = [new("ItemList", "ItemListImpl") { IndexedSetter = "ReplaceItem" }],
        };
        var config = new InterfaceBindingsConfig(Shared, [group]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), config, group).Emit(out var members);

        code.Should().Contain("SetIndex = (realm, self, index, value) => IdlInterfaces.Run(realm, () => self.ReplaceItem(IdlMarshal.ToInterface<ItemImpl>(realm, value, \"Item\"), index)),");
        code.Should().Contain(".Value = IdlMarshal.ToFloat(realm, value)");
        code.Should().Contain(".Raw = (float)AbstractOperations.ToNumber(realm, value)");
        members.Where(m => m.Interface == "Link").Should().ContainSingle().Which.Member.Should().Be("href");
        code.Should().NotContain("\"toString\"");
    }

    [TestMethod]
    public void Members_follow_the_globals_they_are_exposed_in()
    {
        const string idl = """
            [Exposed=(Window,Worker)] interface Gauge {
              readonly attribute long shared;
              [Exposed=Window] readonly attribute long pageOnly;
              [Exposed=Worker] undefined workerOnly();
              [Exposed=ServiceWorker] readonly attribute long elsewhere;
            };
            """;
        var docs = new[] { IdlParser.Parse(idl) };
        var exposure = MemberExposure.From(Surface.WindowSurface.Build(docs),
            Surface.WindowSurface.Build(docs, Surface.WindowSurface.DedicatedWorkerGlobals));
        var model = IdlMerger.Merge(docs);
        var group = Labels with { Interfaces = [new("Gauge", "GaugeImpl")] };
        var config = new InterfaceBindingsConfig(Shared, [group]);

        var emit = () => new InterfaceBindingsEmitter(model, config, group) { Exposure = exposure }.Emit(out _);

        emit.Should().Throw<InvalidOperationException>().WithMessage("Gauge.elsewhere:*");
        var bound = group with { NotImplemented = ["Gauge.elsewhere"] };
        string code = new InterfaceBindingsEmitter(model, new(Shared, [bound]), bound) { Exposure = exposure }.Emit(out _);
        code.Should().Contain("if (!IdlInterfaces.IsWorker(realm))\n        {\n            IdlInterfaces.Getter(realm, prototype, \"pageOnly\"");
        code.Should().Contain("if (IdlInterfaces.IsWorker(realm))\n        {\n            IdlInterfaces.Operation(realm, prototype, \"workerOnly\"");
        code.Should().Contain("\n        IdlInterfaces.Getter(realm, prototype, \"shared\"");
    }

    [TestMethod]
    public void Secure_context_interfaces_and_members_are_installed_only_in_a_secure_realm()
    {
        const string idl = """
            [Global=Window, Exposed=Window] interface Window { [SecureContext] DOMString secretName(); DOMString openName(); };
            [Exposed=(Window,Worker)] interface Gauge {
              readonly attribute long shared;
              [SecureContext] readonly attribute long secret;
              [Exposed=Window, SecureContext] undefined pageSecret();
            };
            [SecureContext] partial interface Gauge { readonly attribute long fromPartial; };
            [Exposed=(Window,Worker), SecureContext] interface Vault { readonly attribute long code; };
            """;
        var docs = new[] { IdlParser.Parse(idl) };
        var exposure = MemberExposure.From(Surface.WindowSurface.Build(docs),
            Surface.WindowSurface.Build(docs, Surface.WindowSurface.DedicatedWorkerGlobals));
        var group = Labels with
        {
            Interfaces = [new("Gauge", "GaugeImpl"), new("Vault", "VaultImpl")],
            Extensions = [new("Window", ["secretName", "openName"])],
            EscapeHatches = ["Window.secretName", "Window.openName"],
        };

        string code = new InterfaceBindingsEmitter(IdlMerger.Merge(docs), new(Shared, [group]), group) { Exposure = exposure }.Emit(out _);

        code.Should().Contain("\n        InstallGauge(realm);\n");
        code.Should().Contain("if (IdlInterfaces.IsSecureContext(realm))\n        {\n            InstallVault(realm);\n        }");
        code.Should().Contain("\n        IdlInterfaces.Getter(realm, prototype, \"code\"", "a member of a secure-only interface needs no guard of its own");
        code.Should().Contain("\n        IdlInterfaces.Getter(realm, prototype, \"shared\"");
        code.Should().Contain("if (IdlInterfaces.IsSecureContext(realm))\n        {\n            IdlInterfaces.Getter(realm, prototype, \"secret\"");
        code.Should().Contain("if (IdlInterfaces.IsSecureContext(realm))\n        {\n            IdlInterfaces.Getter(realm, prototype, \"fromPartial\"");
        code.Should().Contain("if (!IdlInterfaces.IsWorker(realm) && IdlInterfaces.IsSecureContext(realm))\n        {\n            IdlInterfaces.Operation(realm, prototype, \"pageSecret\"");
        code.Should().Contain("if (IdlInterfaces.IsSecureContext(realm))\n        {\n            IdlInterfaces.Operation(realm, prototype, \"secretName\"");
        code.Should().Contain("\n        IdlInterfaces.Operation(realm, prototype, \"openName\"");
    }

    [TestMethod]
    public void Optional_and_nullable_floats_convert_to_a_nullable_float()
    {
        const string idl = "interface Dial { undefined turn(optional float by); undefined set(float? to); };";
        var group = Labels with { Interfaces = [new("Dial", "DialImpl")] };
        var config = new InterfaceBindingsConfig(Shared, [group]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), config, group).Emit(out var members);

        members.Should().OnlyContain(m => m.Kind == BindingKind.Typed);
        code.Should().Contain("var arg0 = value0.IsUndefined ? (float?)null : IdlMarshal.ToFloat(realm, value0);");
        code.Should().Contain("(IdlMarshal.Argument(args, 0).IsNullish ? (float?)null : IdlMarshal.ToFloat(realm, IdlMarshal.Argument(args, 0)))");
    }

    [TestMethod]
    public void Variadic_strings_are_converted_before_the_typed_call()
    {
        const string idl = "interface Tokens { undefined add(DOMString... tokens); };";
        var group = Labels with { Interfaces = [new("Tokens", "TokensImpl")] };
        var config = new InterfaceBindingsConfig(Shared, [group]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), config, group).Emit(out var members);

        members.Should().ContainSingle().Which.Kind.Should().Be(BindingKind.Typed);
        code.Should().Contain("var arg0 = IdlMarshal.DomStringArgs(realm, args, 0);");
        code.Should().Contain("self.Add(arg0);");
    }

    [TestMethod]
    public void Unforgeable_members_are_installed_on_each_instance_not_on_the_prototype()
    {
        const string idl = "interface Place { [LegacyUnforgeable] stringifier attribute USVString href; readonly attribute DOMString note; };";
        var group = Labels with { Interfaces = [new("Place", "PlaceImpl")] };
        var config = new InterfaceBindingsConfig(Shared, [group]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), config, group).Emit(out var members);

        members.Select(m => m.Member).Should().BeEquivalentTo(["href", "toString", "note"]);
        string prototype = code[code.IndexOf("private static void InstallPlace(", StringComparison.Ordinal)..code.IndexOf("private static void InstallPlaceUnforgeable(", StringComparison.Ordinal)];
        string instance = code[code.IndexOf("private static void InstallPlaceUnforgeable(", StringComparison.Ordinal)..];
        prototype.Should().Contain("\"note\"").And.Contain("IdlInterfaces.RegisterUnforgeable<PlaceImpl>(realm, instance => InstallPlaceUnforgeable(realm, instance));")
            .And.NotContain("\"href\"").And.NotContain("\"toString\"");
        instance.Should().Contain("\"href\"").And.Contain("\"toString\"").And.NotContain("\"note\"");
    }

    [TestMethod]
    public void An_anonymous_indexed_setter_binds_a_writable_index_contract()
    {
        const string idl = """
            interface Item {};
            interface Items {
              readonly attribute unsigned long length;
              getter Item (unsigned long index);
              setter undefined (unsigned long index, Item value);
            };
            interface Parts {
              readonly attribute unsigned long length;
              getter (DOMString or Item) (unsigned long index);
              setter undefined (unsigned long index, (DOMString or Item) value);
            };
            """;
        var group = Labels with
        {
            Interfaces = [new("Item", "ItemImpl"), new("Items", "ItemsImpl"), new("Parts", "PartsImpl")],
            Exotics =
            [
                new("Items", "ItemsImpl") { IndexedGetter = "Get", IndexedSetter = "Put" },
                new("Parts", "PartsImpl") { IndexedGetter = "Get", IndexedSetter = "Put" },
            ],
            EscapeHatches = ["Parts.indexedGetter", "Parts.indexedSetter"],
        };
        var config = new InterfaceBindingsConfig(Shared, [group]);
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), config, group).Emit(out var members);

        code.Should().Contain("internal static readonly IdlLegacyObject<ItemsImpl>.Indexed ItemsProperties = new(");
        code.Should().Contain("SetIndex = (realm, self, index, value) => IdlInterfaces.Run(realm, () => self.Put(IdlMarshal.ToInterface<ItemImpl>(realm, value, \"Item\"), index)),");
        code.Should().Contain("? PartsIndexedGetter(realm, self, index) : JsValue.Null");
        code.Should().Contain("private static partial void PartsIndexedSetter(JsRealm realm, PartsImpl self, JsValue value, int index);");
        members.Should().Contain(new BoundMember("Parts", "indexedSetter", BindingKind.EscapeHatch));

        var unlisted = () => new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), new(Shared, [group with { EscapeHatches = [] }]), group with { EscapeHatches = [] }).Emit(out _);
        unlisted.Should().Throw<InvalidOperationException>().WithMessage("*Parts.indexed*");
    }

    [TestMethod]
    public void Trusted_Types_unions_convert_only_through_the_sink_check()
    {
        const string idl = """
            interface TrustedHTML {};
            interface TrustedScript {};
            interface TrustedScriptURL {};
            typedef (TrustedHTML or TrustedScript or TrustedScriptURL) TrustedType;
            interface Box {
              attribute (TrustedHTML or [LegacyNullToEmptyString] DOMString) markup;
              undefined load((TrustedScriptURL or USVString) url);
              undefined put(DOMString name, (TrustedType or DOMString) value);
            };
            """;
        var group = Labels with
        {
            Interfaces = [new("Box", "BoxImpl")],
            EscapeHatches = ["Box.put"],
        };
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), new(Shared, [group]), group).Emit(out _);

        code.Should().Contain(".Markup = TrustedTypeSinks.HtmlNullAsEmpty(realm, value, \"Box markup\")");
        code.Should().Contain("var arg0 = TrustedTypeSinks.ScriptUrl(realm, IdlMarshal.Argument(args, 0), \"Box load\");");
        code.Should().Contain("private static partial JsValue BoxPut(JsRealm realm, BoxImpl self, JsValue[] args);");

        var plain = group with { EscapeHatches = [] };
        var unbound = () => new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), new(Shared, [plain]), plain).Emit(out _);
        unbound.Should().Throw<InvalidOperationException>().WithMessage("Box.put:*");
    }

    [TestMethod]
    public void Overloaded_constructors_need_an_escape_hatch()
    {
        const string idl = "interface Turn { constructor(DOMString a); constructor(DOMString a, DOMString b, DOMString c); };";
        var group = Labels with { Interfaces = [new("Turn", "TurnImpl")], EscapeHatches = ["Turn.constructor"] };
        string code = new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), new(Shared, [group]), group).Emit(out _);

        code.Should().Contain("IdlInterfaces.DefineConstructible<TurnImpl>(realm, \"Turn\", null, 1, args => ConstructTurn(realm, args));");

        var plain = group with { EscapeHatches = [] };
        var act = () => new InterfaceBindingsEmitter(IdlMerger.Merge([IdlParser.Parse(idl)]), new(Shared, [plain]), plain).Emit(out _);
        act.Should().Throw<InvalidOperationException>().WithMessage("*overloaded constructors*");
    }

    [TestMethod]
    public void An_anonymous_indexed_getter_binds_only_through_a_named_exotic_member()
    {
        const string idl = "interface Items { readonly attribute unsigned long length; getter Marker (unsigned long index); }; interface Marker {};";
        var model = IdlMerger.Merge([IdlParser.Parse(idl)]);
        var group = Labels with
        {
            Interfaces = [new("Items", "ItemsImpl"), new("Marker", "MarkerImpl")],
            Exotics = [new("Items", "ItemsImpl") { IndexedGetter = "ItemAt" }],
        };
        string code = new InterfaceBindingsEmitter(model, new(Shared, [group]), group).Emit(out _);
        code.Should().Contain("(uint)index < (uint)self.Length ? IdlInterfaces.Wrap(realm, self.ItemAt(index)) : JsValue.Null");
        code.Should().Contain("IdlInterfaces.ArrayValuesIterator(realm, prototype);");

        var unnamed = group with { Exotics = [new("Items", "ItemsImpl")] };
        var act = () => new InterfaceBindingsEmitter(model, new(Shared, [unnamed]), unnamed).Emit(out _);
        act.Should().Throw<InvalidOperationException>();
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
