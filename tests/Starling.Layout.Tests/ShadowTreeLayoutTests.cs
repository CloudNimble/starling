// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Media;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Incremental;
using Starling.Layout.Text;
using Starling.Layout.Verification;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests;

/// <summary>Boxes are built from the flat tree (CSS Shadow 1 §4.1): a host
/// renders its shadow tree, and a slot renders its assigned nodes or its
/// fallback content.</summary>
[TestClass]
[Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#flattening", "4.1")]
public sealed class ShadowTreeLayoutTests
{
    private static readonly Size Viewport = new(400, 600);

    private static readonly ShadowRootInit Open = new()
    {
        Mode = ShadowRootMode.Open,
        DelegatesFocus = false,
        SlotAssignment = SlotAssignmentMode.Named,
        Clonable = false,
        Serializable = false,
    };

    [SpecFact]
    public void A_host_renders_its_shadow_tree_instead_of_its_light_children()
    {
        var doc = HtmlParser.Parse("<body><div id=host><span id=light>light text</span></div><p>after</p></body>");
        var root = doc.GetElementById("host")!.AttachShadow(Open with { Mode = ShadowRootMode.Closed });
        root.InnerHTML = "<p id=inner>shadow text</p>";

        var box = Layout(doc, new StyleEngine(new CustomPropertyRegistry()));

        LaidOutText(box).Should().Equal("shadow text", "after");
        FindById(box, "light").Should().BeNull();
        var host = FindById(box, "host")!;
        var inner = FindById(box, "inner")!;
        IsDescendant(inner, host).Should().BeTrue();
        host.Frame.Height.Should().BeGreaterThan(0);
    }

    [SpecFact]
    public void A_host_with_an_empty_shadow_tree_renders_nothing()
    {
        var doc = HtmlParser.Parse("<body><div id=host>light text<b>bold</b></div></body>");
        doc.GetElementById("host")!.AttachShadow(Open);

        var box = Layout(doc, new StyleEngine(new CustomPropertyRegistry()));

        LaidOutText(box).Should().BeEmpty();
        FindById(box, "host")!.Frame.Height.Should().Be(0);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#find-a-slot", "4.2.2.3")]
    public void Slots_render_assigned_nodes_by_name_or_their_fallback_content()
    {
        var doc = HtmlParser.Parse("""
            <body><div id=host><p id=body>Body</p><h1 id=title slot=title>Title</h1><i slot=missing>Lost</i>bare text</div></body>
            """);
        var root = doc.GetElementById("host")!.AttachShadow(Open);
        root.InnerHTML = """
            <header id=header><slot name=title>fallback title</slot></header>
            <main id=main><slot>fallback body</slot></main>
            <footer id=footer><slot name=footer>fallback footer</slot></footer>
            """;

        var box = Layout(doc, new StyleEngine(new CustomPropertyRegistry()));

        LaidOutText(box).Should().Equal("Title", "Body", "bare text", "fallback footer");
        IsDescendant(FindById(box, "title")!, FindById(box, "header")!).Should().BeTrue();
        IsDescendant(FindById(box, "body")!, FindById(box, "main")!).Should().BeTrue();
        // The shadow tree's order decides the position, not the order of the host's children.
        FindById(box, "header")!.Frame.Y.Should().BeLessThan(FindById(box, "main")!.Frame.Y);
        FindById(box, "main")!.Frame.Y.Should().BeLessThan(FindById(box, "footer")!.Frame.Y);
        // A slot is display: contents, so it has no box of its own.
        FindByTag(box, "slot").Should().BeNull();
    }

    [SpecFact]
    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#selectors-data-model", "3.2.1")]
    public void A_shadow_sheet_sizes_only_the_boxes_of_its_own_tree_and_its_host()
    {
        var doc = HtmlParser.Parse("<body style='margin:0'><div id=host></div><div id=outer class=box></div></body>");
        var root = doc.GetElementById("host")!.AttachShadow(Open);
        root.InnerHTML = "<div id=inner class=box></div>";
        var style = new StyleEngine(new CustomPropertyRegistry());
        style.AddStyleSheet(CssParser.ParseStyleSheet(":host { width: 200px; } .box { width: 100px; height: 40px; }"), root);

        var box = Layout(doc, style);

        FindById(box, "inner")!.Frame.Width.Should().Be(100);
        FindById(box, "inner")!.Frame.Height.Should().Be(40);
        FindById(box, "host")!.Frame.Width.Should().Be(200);
        FindById(box, "host")!.Frame.Height.Should().Be(40);
        FindById(box, "outer")!.Frame.Width.Should().Be(400);
        FindById(box, "outer")!.Frame.Height.Should().Be(0);
    }

    [SpecFact]
    public void A_nested_host_inside_a_slot_renders_through_both_trees()
    {
        var doc = HtmlParser.Parse("<body><div id=outer><span id=content>content</span></div></body>");
        var outerRoot = doc.GetElementById("outer")!.AttachShadow(Open);
        outerRoot.InnerHTML = "<section id=inner><slot></slot></section>";
        var innerRoot = outerRoot.GetElementById("inner")!.AttachShadow(Open);
        innerRoot.InnerHTML = "<b id=label>label: </b><slot></slot>";

        var box = Layout(doc, new StyleEngine(new CustomPropertyRegistry()));

        LaidOutText(box).Should().Equal("label: ", "content");
        IsDescendant(FindById(box, "content")!, FindById(box, "inner")!).Should().BeTrue();
    }

    [Spec("css-conditional-5", "https://drafts.csswg.org/css-conditional-5/#container-queries", "5")]
    [SpecFact]
    public void Container_units_follow_the_flat_tree_into_shadow_trees_and_slots()
    {
        var doc = HtmlParser.Parse(
            "<body style=\"margin:0\"><div class=c><div id=host class=t><div id=s>slotted</div></div></div></body>");
        var root = doc.GetElementById("host")!.AttachShadow(Open);
        root.InnerHTML = "<div id=k>shadow</div><section style=\"line-height: 20cqw\"><slot></slot></section>";
        var style = new StyleEngine(new CustomPropertyRegistry())
        {
            MediaContext = new MediaContext(ViewportWidthPx: Viewport.Width, ViewportHeightPx: Viewport.Height),
        };
        style.AddStyleSheet(CssParser.ParseStyleSheet(
            ".c { width: 200px; container-type: inline-size; } .t { line-height: 10cqw; }"));

        var box = Layout(doc, style);

        FindById(box, "k")!.Frame.Height.Should().Be(20, "k inherits 10cqw of the 200px container from its host");
        FindById(box, "s")!.Frame.Height.Should().Be(40, "s inherits 20cqw of the container from the element around its slot");
    }

    [SpecFact]
    public void A_retained_layout_follows_a_shadow_root_attached_after_the_first_layout()
    {
        var doc = HtmlParser.Parse("<body><p>before</p><div id=host><span>light text</span></div><p>after</p></body>");
        doc.RecordLayoutMutations = true;
        var host = doc.GetElementById("host")!;
        var session = new LayoutSession(new StyleEngine(new CustomPropertyRegistry()));
        LaidOutText(Relayout(session, doc)).Should().Equal("before", "light text", "after");

        var root = host.AttachShadow(Open);
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "after");

        root.InnerHTML = "<p id=inner>shadow text</p>";
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "shadow text", "after");

        ((Starling.Dom.Text)root.GetElementById("inner")!.FirstChild!).Data = "changed shadow text";
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "changed shadow text", "after");

        // A child of the host that no slot takes still has no box.
        var late = doc.CreateElement("em");
        late.TextContent = "late light";
        host.AppendChild(late);
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "changed shadow text", "after");

        var slot = doc.CreateElement("slot");
        slot.SetAttribute("name", "late");
        root.AppendChild(slot);
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "changed shadow text", "after");

        late.SetAttribute("slot", "late");
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "changed shadow text", "late light", "after");

        slot.SetAttribute("name", "");
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "changed shadow text", "light text", "after");

        slot.RemoveFromParent();
        LaidOutText(RelayoutAndVerify(session, doc)).Should().Equal("before", "changed shadow text", "after");
    }

    [SpecFact]
    [Spec("css-animations-1", "https://drafts.csswg.org/css-animations-1/#animations", "3")]
    public void A_static_tree_is_checked_against_the_elements_of_the_flat_tree()
    {
        const string keyframes = "@keyframes grow { from { width: 10px; } to { width: 100px; } } .grow { animation: grow 1s linear; }";

        // An animation inside the shadow tree changes a rendered style.
        var animatedShadow = HtmlParser.Parse("<body><div id=host></div></body>");
        var shadowRoot = animatedShadow.GetElementById("host")!.AttachShadow(Open);
        shadowRoot.InnerHTML = "<div class=grow></div>";
        var shadowStyle = new StyleEngine(new CustomPropertyRegistry());
        shadowStyle.AddStyleSheet(CssParser.ParseStyleSheet(keyframes), shadowRoot);
        var shadowTree = Layout(animatedShadow, shadowStyle);

        LayoutEngine.StaticTreeHoldsAt(shadowStyle, animatedShadow, shadowTree, nowMs: 500).Should().BeFalse();

        // A light child that no slot takes is not rendered, so its animation
        // changes nothing in the tree.
        var animatedLight = HtmlParser.Parse("<body><div id=host><div class=grow></div></div></body>");
        animatedLight.GetElementById("host")!.AttachShadow(Open).InnerHTML = "<p>shadow</p>";
        var lightStyle = new StyleEngine(new CustomPropertyRegistry());
        lightStyle.AddStyleSheet(CssParser.ParseStyleSheet(keyframes));
        var lightTree = Layout(animatedLight, lightStyle);

        LayoutEngine.StaticTreeHoldsAt(lightStyle, animatedLight, lightTree, nowMs: 500).Should().BeTrue();
    }

    // -- helpers ---------------------------------------------------------

    private static BlockBox Layout(Document doc, StyleEngine style)
        => new LayoutEngine(style).LayoutDocument(doc, Viewport);

    private static BlockBox Relayout(LayoutSession session, Document doc)
        => session.Layout(doc, Viewport, DefaultTextMeasurer.Instance, nowMs: null);

    // The retained tree must equal a full rebuild of the document as it stands.
    private static BlockBox RelayoutAndVerify(LayoutSession session, Document doc)
    {
        var retained = Relayout(session, doc);
        LayoutVerifier.FindFirstDivergence(retained, Layout(doc, new StyleEngine(new CustomPropertyRegistry()))).Should().BeNull();
        return retained;
    }

    // The text that reached a line box, in box tree order, without the
    // whitespace-only runs between blocks.
    private static List<string> LaidOutText(Box.Box root)
    {
        var texts = new List<string>();
        Collect(root);
        return texts;

        void Collect(Box.Box box)
        {
            if (box is TextBox { Fragments.Count: > 0 } text && !string.IsNullOrWhiteSpace(text.Text))
            {
                texts.Add(text.Text);
            }

            foreach (var child in box.Children)
            {
                Collect(child);
            }
        }
    }

    private static Box.Box? FindById(Box.Box box, string id) => Find(box, b => b.Element?.Id == id);

    private static Box.Box? FindByTag(Box.Box box, string localName) => Find(box, b => b.Element?.LocalName == localName);

    private static Box.Box? Find(Box.Box box, Func<Box.Box, bool> predicate)
    {
        if (predicate(box))
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (Find(child, predicate) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static bool IsDescendant(Box.Box box, Box.Box ancestor)
    {
        for (var parent = box.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
