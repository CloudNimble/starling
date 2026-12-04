// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Dom.Tests;

/// <summary>CSS Shadow 1 §4.1 flat tree over DOM §4.2.2.3 slot assignment.</summary>
[TestClass]
[Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#flattening", "4.1")]
public sealed class FlatTreeTests
{
    private static readonly ShadowRootInit Open = new()
    {
        Mode = ShadowRootMode.Open,
        DelegatesFocus = false,
        SlotAssignment = SlotAssignmentMode.Named,
        Clonable = false,
        Serializable = false,
    };

    [SpecFact]
    public void A_node_without_a_shadow_root_yields_its_dom_children()
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        var a = div.AppendChild(doc.CreateElement("a"));
        var text = div.AppendChild(doc.CreateTextNode("t"));
        var lightSlot = doc.CreateElement("slot");
        var fallback = lightSlot.AppendChild(doc.CreateElement("b"));

        Flat(div).Should().Equal(a, text);
        Flat(lightSlot).Should().Equal(fallback);
        Flat(doc.CreateElement("p")).Should().BeEmpty();
    }

    [SpecFact]
    public void A_host_yields_its_shadow_children_and_not_its_light_children()
    {
        var doc = new Document();
        var host = doc.CreateElement("div");
        var light = host.AppendChild(doc.CreateElement("i"));
        var root = host.AttachShadow(Open);

        Flat(host).Should().BeEmpty();

        var inner = root.AppendChild(doc.CreateElement("p"));
        var text = root.AppendChild(doc.CreateTextNode("t"));

        Flat(host).Should().Equal(inner, text);
        FlatTree.InheritanceParent((Element)inner).Should().BeSameAs(host);
        FlatTree.InheritanceParent((Element)light).Should().BeSameAs(host);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#find-a-slot", "4.2.2.3")]
    public void Slots_take_host_children_by_name_and_fall_back_to_their_own_children()
    {
        var doc = new Document();
        var host = doc.CreateElement("div");
        var root = host.AttachShadow(Open);
        var title = Slot(doc, "title");
        var body = Slot(doc, "");
        var footer = Slot(doc, "footer");
        var footerFallback = footer.AppendChild(doc.CreateTextNode("default footer"));
        var titleFallback = title.AppendChild(doc.CreateTextNode("default title"));
        root.AppendChild(title);
        var wrapper = (Element)root.AppendChild(doc.CreateElement("section"));
        wrapper.AppendChild(body);
        root.AppendChild(footer);

        var first = host.AppendChild(doc.CreateTextNode("first"));
        var heading = Slotted(doc, "h1", "title");
        host.AppendChild(heading);
        var comment = host.AppendChild(doc.CreateComment("not slottable"));
        var paragraph = (Element)host.AppendChild(doc.CreateElement("p"));
        var grandchild = Slotted(doc, "b", "footer");
        paragraph.AppendChild(grandchild);
        var unknown = Slotted(doc, "u", "missing");
        host.AppendChild(unknown);
        var secondHeading = Slotted(doc, "h2", "title");
        host.AppendChild(secondHeading);

        Flat(host).Should().Equal(title, wrapper, footer);
        Flat(title).Should().Equal(heading, secondHeading);
        Flat(body).Should().Equal(first, paragraph);
        // Only children of the host are slottable, so the footer keeps its fallback.
        Flat(footer).Should().Equal(footerFallback);
        Flat(paragraph).Should().Equal(grandchild);
        titleFallback.ParentNode.Should().BeSameAs(title);

        FlatTree.InheritanceParent(heading).Should().BeSameAs(title);
        FlatTree.InheritanceParent(paragraph).Should().BeSameAs(body);
        FlatTree.InheritanceParent(grandchild).Should().BeSameAs(paragraph);
        FlatTree.InheritanceParent(unknown).Should().BeSameAs(host);
        FlatTree.InheritanceParent(body).Should().BeSameAs(wrapper);
        FlatTree.InheritanceParent(title).Should().BeSameAs(host);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#find-a-slot", "4.2.2.3")]
    public void Only_the_first_slot_of_a_name_in_tree_order_takes_nodes()
    {
        var doc = new Document();
        var host = doc.CreateElement("div");
        var root = host.AttachShadow(Open);
        var first = Slot(doc, "");
        var second = Slot(doc, "");
        var secondFallback = second.AppendChild(doc.CreateTextNode("fallback"));
        root.AppendChild(first);
        root.AppendChild(second);
        var child = host.AppendChild(doc.CreateElement("p"));

        Flat(first).Should().Equal(child);
        Flat(second).Should().Equal(secondFallback);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-slotable-name", "4.2.2.2")]
    public void Assignment_follows_changes_to_the_host_children_the_slots_and_their_names()
    {
        var doc = new Document();
        var html = doc.AppendChild(doc.CreateElement("html"));
        var host = doc.CreateElement("div");
        html.AppendChild(host);
        var root = host.AttachShadow(Open);
        var named = Slot(doc, "a");
        var unnamed = Slot(doc, "");
        root.AppendChild(named);
        root.AppendChild(unnamed);
        var child = (Element)host.AppendChild(doc.CreateElement("p"));

        Flat(unnamed).Should().Equal(child);
        Flat(named).Should().BeEmpty();

        child.SetAttribute("slot", "a");

        Flat(named).Should().Equal(child);
        Flat(unnamed).Should().BeEmpty();

        named.SetAttribute("name", "b");

        Flat(named).Should().BeEmpty();
        FlatTree.InheritanceParent(child).Should().BeSameAs(host);

        child.RemoveAttribute("slot");
        var late = host.AppendChild(doc.CreateTextNode("late"));

        Flat(unnamed).Should().Equal(child, late);

        unnamed.RemoveFromParent();

        Flat(host).Should().Equal(named);
        FlatTree.InheritanceParent(child).Should().BeSameAs(host);

        var replacement = Slot(doc, "");
        root.AppendChild(replacement);
        child.RemoveFromParent();

        Flat(replacement).Should().Equal(late);
    }

    [SpecFact]
    public void A_slot_assigned_to_a_slot_of_an_inner_shadow_tree_nests()
    {
        var doc = new Document();
        var outerHost = doc.CreateElement("div");
        var outerRoot = outerHost.AttachShadow(Open);
        var innerHost = (Element)outerRoot.AppendChild(doc.CreateElement("section"));
        var passed = Slot(doc, "");
        innerHost.AppendChild(passed);
        var innerRoot = innerHost.AttachShadow(Open);
        var innerSlot = Slot(doc, "");
        innerRoot.AppendChild(innerSlot);
        var content = outerHost.AppendChild(doc.CreateElement("p"));

        Flat(outerHost).Should().Equal(innerHost);
        Flat(innerHost).Should().Equal(innerSlot);
        Flat(innerSlot).Should().Equal(passed);
        Flat(passed).Should().Equal(content);
        FlatTree.InheritanceParent(passed).Should().BeSameAs(innerSlot);
    }

    private static List<Node> Flat(Node parent)
    {
        var nodes = new List<Node>();
        foreach (var node in FlatTree.Children(parent))
        {
            nodes.Add(node);
        }

        return nodes;
    }

    private static Element Slot(Document doc, string name)
    {
        var slot = doc.CreateElement("slot");
        if (name.Length > 0)
        {
            slot.SetAttribute("name", name);
        }

        return slot;
    }

    private static Element Slotted(Document doc, string tag, string slot)
    {
        var element = doc.CreateElement(tag);
        element.SetAttribute("slot", slot);
        return element;
    }
}
