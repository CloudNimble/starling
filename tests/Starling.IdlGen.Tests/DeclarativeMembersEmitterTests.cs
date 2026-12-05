// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.IdlGen.Emit;
using Starling.IdlGen.Merging;
using Starling.IdlGen.Parsing;
using Starling.IdlGen.Surface;

namespace Starling.IdlGen.Tests;

[TestClass]
public class DeclarativeMembersEmitterTests
{
    private const string Idl = """
        [Exposed=Window] interface EventTarget {};
        [Exposed=Window] interface Node : EventTarget { const unsigned short ELEMENT_NODE = 1; };
        [Exposed=Window] interface Element : Node { [Reflect] attribute DOMString id; };
        [Exposed=Window] interface HTMLElement : Element {
          [Reflect] attribute DOMString title;
          attribute (boolean or unrestricted double or DOMString)? hidden;
          [ReflectSetter] attribute long tabIndex;
        };
        [Exposed=Window] interface HTMLMediaElement : HTMLElement {
          const unsigned short HAVE_NOTHING = 0;
          [ReflectURL] attribute USVString src;
        };
        [Exposed=Window] interface HTMLAudioElement : HTMLMediaElement {};
        [Exposed=Window] interface HTMLAnchorElement : HTMLElement {};
        [Exposed=Window] interface Document : Node { attribute [LegacyNullToEmptyString] DOMString fgColor; };
        [Exposed=Window] interface HTMLBodyElement : HTMLElement {
          [Reflect="alink"] attribute [LegacyNullToEmptyString] DOMString aLink;
        };
        [Exposed=Window] interface HTMLInputElement : HTMLElement {
          [Reflect, ReflectNonNegative] attribute long maxLength;
          [Reflect, ReflectPositive, ReflectDefault=20] attribute unsigned long size;
          [ReflectSetter] attribute DOMString type;
          [Reflect="for"] readonly attribute DOMTokenList htmlFor;
          attribute DOMString value;
          undefined select();
        };
        [Exposed=Window] interface HTMLTableCellElement : HTMLElement {
          [Reflect, ReflectDefault=1, ReflectRange=(1, 1000)] attribute unsigned long colSpan;
        };
        [Exposed=Window] interface ElementInternals {};
        [Exposed=Window] interface NodeFilterLike { const unsigned long SHOW_ALL = 0xFFFFFFFF; };
        [Global=Window, Exposed=Window] interface Window : EventTarget { readonly attribute DOMString name; };
        [Exposed=Worker] interface WorkerOnly { const short A = 1; };
        interface mixin GlobalEventHandlers {
          attribute EventHandler onclick;
          attribute EventHandler ontouchstart;
          [SecureContext] attribute EventHandler onpointerrawupdate;
        };
        interface mixin WindowEventHandlers { attribute EventHandler onhashchange; };
        interface mixin ARIAMixin {
          [Reflect="aria-label"] attribute DOMString? ariaLabel;
          [Reflect="aria-activedescendant"] attribute Element? ariaActiveDescendantElement;
          [Reflect="aria-controls"] attribute FrozenArray<Element>? ariaControlsElements;
        };
        interface mixin HyperlinkElementUtils {
          readonly attribute USVString origin;
          attribute USVString protocol;
        };
        interface mixin HTMLHyperlinkElementUtils { [ReflectSetter] stringifier attribute USVString href; };
        HTMLAnchorElement includes HyperlinkElementUtils;
        HTMLAnchorElement includes HTMLHyperlinkElementUtils;
        HTMLElement includes GlobalEventHandlers;
        Window includes GlobalEventHandlers;
        Window includes WindowEventHandlers;
        HTMLBodyElement includes WindowEventHandlers;
        Element includes ARIAMixin;
        ElementInternals includes ARIAMixin;
        """;

    private static readonly (string Tag, string Interface)[] Tags =
    [
        ("audio", "HTMLAudioElement"), ("body", "HTMLBodyElement"), ("section", "HTMLElement"),
    ];

    private static string Emit(out List<DeclarativeMember> members, params (string Tag, string Interface)[] tags)
    {
        var docs = new[] { IdlParser.Parse(Idl) };
        return new DeclarativeMembersEmitter(IdlMerger.Merge(docs), WindowSurface.Build(docs),
            WindowSurface.Build(docs, WindowSurface.DedicatedWorkerGlobals))
            .Emit(tags.Length > 0 ? tags : Tags, [], out members);
    }

    [TestMethod]
    public void Generated_file_matches_committed_baseline()
    {
        // If this fails, run `dotnet run --project tools/Starling.IdlGen -- emit`
        // and review the diff before committing.
        string root = FindRepoRoot();
        string expected = File.ReadAllText(Path.Combine(root, "src", "Starling.Bindings", "Generated", "DeclarativeMembers.g.cs"));
        string actual = Program.EmitDeclarativeMembers(Path.Combine(root, "testdata", "webref", "idl"), root, out _);
        actual.ReplaceLineEndings("\n").Should().Be(expected.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void A_parent_interface_comes_before_its_children_and_tags_keep_their_rows()
    {
        string code = Emit(out _);
        code.IndexOf("(\"HTMLMediaElement\", \"HTMLElement\")", StringComparison.Ordinal).Should().BePositive()
            .And.BeLessThan(code.IndexOf("(\"HTMLAudioElement\", \"HTMLMediaElement\")", StringComparison.Ordinal));
        code.Should().Contain("(\"audio\", \"HTMLAudioElement\"),").And.Contain("(\"section\", \"HTMLElement\"),");
        code.Should().NotContain("(\"HTMLElement\", \"Element\")", "the binding creates HTMLElement itself");
    }

    [TestMethod]
    public void A_tag_with_an_interface_that_is_not_an_HTML_element_interface_fails()
    {
        var act = () => Emit(out _, ("x", "ElementInternals"));
        act.Should().Throw<InvalidOperationException>().WithMessage("*'x'*'ElementInternals'*");
    }

    [TestMethod]
    public void Each_reflection_rule_gives_its_runtime_call()
    {
        string code = Emit(out _);
        code.Should().Contain("m.Str(\"title\", \"title\");");
        code.Should().Contain("m.StrNullToEmpty(\"aLink\", \"alink\");");
        code.Should().Contain("m.Url(\"src\", \"src\");");
        code.Should().Contain("m.NonNegativeLong(\"maxLength\", \"maxlength\", -1);");
        code.Should().Contain("m.PositiveUnsignedLong(\"size\", \"size\", 20, fallback: false);");
        code.Should().Contain("m.UnsignedLong(\"colSpan\", \"colspan\", 1, 1, 1000);");
        code.Should().Contain("m.TokenList(\"htmlFor\", \"for\");");
        code.Should().Contain("m.NullableStr(\"ariaLabel\", \"aria-label\");");
        code.Should().Contain("m.ElementRef(\"ariaActiveDescendantElement\", \"aria-activedescendant\");");
        code.Should().Contain("m.ElementArray(\"ariaControlsElements\", \"aria-controls\");");
        code.Should().Contain("m.Hidden(\"hidden\", \"hidden\");");
        code.Should().Contain("m.TabIndex(\"tabIndex\", \"tabindex\");");
        code.Should().Contain("m.HyperlinkPart(\"origin\");").And.Contain("m.HyperlinkPart(\"protocol\");");
        code.Should().Contain("m.HyperlinkHref(\"href\", \"href\");");
        code.Should().Contain("m.BodyAttribute(\"fgColor\", \"text\");");
    }

    [TestMethod]
    public void A_Trusted_Types_union_reflects_only_through_its_sink_check()
    {
        const string idl = """
            [Exposed=Window] interface EventTarget {};
            [Exposed=Window] interface Node : EventTarget {};
            [Exposed=Window] interface Element : Node {};
            [Exposed=Window] interface HTMLElement : Element {};
            [Exposed=Window] interface HTMLScriptElement : HTMLElement { [ReflectURL] attribute (TrustedScriptURL or USVString) src; };
            [Exposed=Window] interface HTMLSinkElement : HTMLElement {
              [ReflectURL] attribute (TrustedScriptURL or USVString) code;
              [Reflect] attribute (TrustedHTML or DOMString) markup;
            };
            [Global=Window, Exposed=Window] interface Window : EventTarget {};
            """;
        var docs = new[] { IdlParser.Parse(idl) };

        string code = new DeclarativeMembersEmitter(IdlMerger.Merge(docs), WindowSurface.Build(docs),
            WindowSurface.Build(docs, WindowSurface.DedicatedWorkerGlobals))
            .Emit([("script", "HTMLScriptElement"), ("sink", "HTMLSinkElement")], [], out var members);

        code.Should().Contain("m.TrustedSinkUrl(\"src\", \"src\");").And.NotContain("\"code\"").And.NotContain("\"markup\"");
        members.Single(m => m.Member == "code").Kind.Should().Be(DeclarativeKind.NeedsCode);
        members.Single(m => m.Member == "markup").Kind.Should().Be(DeclarativeKind.NeedsCode);
    }

    [TestMethod]
    public void Members_with_behavior_are_classified_and_not_emitted()
    {
        string code = Emit(out var members);
        code.Should().NotContain("\"type\"").And.NotContain("\"value\"").And.NotContain("select");

        DeclarativeKind Kind(string iface, string member) =>
            members.Single(m => m.Interface == iface && m.Member == member).Kind;
        Kind("HTMLInputElement", "type").Should().Be(DeclarativeKind.NeedsCode);
        Kind("HTMLInputElement", "value").Should().Be(DeclarativeKind.NeedsCode);
        Kind("HTMLInputElement", "select").Should().Be(DeclarativeKind.NeedsCode);
        Kind("HTMLInputElement", "maxLength").Should().Be(DeclarativeKind.Reflected);
        // ElementInternals includes ARIAMixin as storage, without content attributes.
        Kind("ElementInternals", "ariaLabel").Should().Be(DeclarativeKind.Reflected);
        code.Should().Contain("m.InternalsAriaString(\"ariaLabel\");");
        Kind("Element", "ariaLabel").Should().Be(DeclarativeKind.Reflected);
        // A body handler from WindowEventHandlers forwards to the Window.
        Kind("HTMLBodyElement", "onhashchange").Should().Be(DeclarativeKind.EventHandler);
        Kind("Window", "onhashchange").Should().Be(DeclarativeKind.EventHandler);
        Kind("Window", "ontouchstart").Should().Be(DeclarativeKind.NotExposed);
        Kind("HTMLElement", "ontouchstart").Should().Be(DeclarativeKind.NotExposed);
        members.Should().NotContain(m => m.Interface == "WorkerOnly");
    }

    [TestMethod]
    public void Handlers_and_constants_go_to_the_object_Web_IDL_names()
    {
        string code = Emit(out _);
        string Block(string header)
        {
            int start = code.IndexOf(header, StringComparison.Ordinal);
            start.Should().BePositive(header);
            return code[start..code.IndexOf("        }", start, StringComparison.Ordinal)];
        }

        Block("if (m.Global(\"Window\"))").Should().Contain("m.Handler(\"click\", reflectWindow: false);").And.Contain("m.Handler(\"hashchange\", reflectWindow: false);")
            .And.NotContain("touchstart");
        Block("if (m.Interface(\"HTMLElement\"))").Should().Contain("m.Handler(\"click\", reflectWindow: false);").And.NotContain("hashchange");
        Block("if (m.Interface(\"HTMLMediaElement\"))").Should().Contain("m.Constant(\"HAVE_NOTHING\", 0);");
        Block("if (m.Interface(\"NodeFilterLike\"))").Should().Contain("m.Constant(\"SHOW_ALL\", 0xFFFFFFFF);");
        code.Should().NotContain("m.Interface(\"HTMLAudioElement\")", "an interface with no generated member has no block");
    }

    [TestMethod]
    public void Secure_context_handlers_are_installed_only_in_a_secure_realm()
    {
        string code = Emit(out _);

        code.Should().Contain("if (m.Interface(\"HTMLElement\") && m.IsSecureContext)\n        {\n            m.Handler(\"pointerrawupdate\", reflectWindow: false);\n        }");
        code.Should().Contain("if (m.Global(\"Window\") && m.IsSecureContext)\n        {\n            m.Handler(\"pointerrawupdate\", reflectWindow: false);\n        }");
        code.Split("m.Handler(\"pointerrawupdate\"").Should().HaveCount(3, "each handler is defined once, behind its guard");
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
