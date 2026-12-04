// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Dom.Tests;

/// <summary>DOM §4.8 shadow roots in the node model: attachment, roots,
/// connectedness and the walks that cross a shadow boundary.</summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#interface-shadowroot", "4.8")]
public sealed class ShadowRootTests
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
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-attach-a-shadow-root", "4.9")]
    public void AttachShadow_links_the_root_to_its_host_without_making_it_a_child()
    {
        var doc = new Document();
        var host = doc.CreateElement("div");
        host.AppendChild(doc.CreateElement("i"));

        var root = host.AttachShadow(Open with { Mode = ShadowRootMode.Closed, DelegatesFocus = true });

        root.Host.Should().BeSameAs(host);
        root.Mode.Should().Be(ShadowRootMode.Closed);
        root.DelegatesFocus.Should().BeTrue();
        root.SlotAssignment.Should().Be(SlotAssignmentMode.Named);
        root.OwnerDocument.Should().BeSameAs(doc);
        root.ParentNode.Should().BeNull();
        root.Kind.Should().Be(NodeKind.DocumentFragment);
        host.ShadowRoot.Should().BeSameAs(root);
        host.OpenShadowRoot.Should().BeNull();
        host.ChildNodes.Should().ContainSingle();
        host.Descendants().Should().NotContain(root);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#valid-shadow-host-name", "4.9")]
    [DataRow("div", true)]
    [DataRow("span", true)]
    [DataRow("body", true)]
    [DataRow("h6", true)]
    [DataRow("x-widget", true)]
    [DataRow("a", false)]
    [DataRow("img", false)]
    [DataRow("h7", false)]
    [DataRow("font-face", false)]
    public void AttachShadow_accepts_only_valid_shadow_host_names(string name, bool valid)
    {
        var doc = new Document();
        var act = () => doc.CreateElement(name).AttachShadow(Open);

        if (valid)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
        }
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-attach-a-shadow-root", "4.9")]
    public void AttachShadow_throws_for_a_second_root_and_outside_the_html_namespace()
    {
        var doc = new Document();
        var host = doc.CreateElement("div");
        var root = host.AttachShadow(Open);
        var svg = doc.CreateElementNS("http://www.w3.org/2000/svg", "div");

        var again = () => host.AttachShadow(Open);
        var foreign = () => svg.AttachShadow(Open);

        again.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
        foreign.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
        host.ShadowRoot.Should().BeSameAs(root);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#connected", "4.2.2")]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-getrootnode", "4.4")]
    public void A_shadow_tree_is_connected_through_its_host_and_has_the_shadow_root_as_root()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var host = doc.CreateElement("div");
        var root = host.AttachShadow(Open);
        var inner = doc.CreateElement("p");
        root.AppendChild(inner);

        inner.IsConnected.Should().BeFalse();
        inner.GetRootNode(new GetRootNodeOptions(Composed: true)).Should().BeSameAs(host);

        html.AppendChild(host);

        inner.IsConnected.Should().BeTrue();
        root.IsConnected.Should().BeTrue();
        inner.GetRootNode(default).Should().BeSameAs(root);
        inner.GetRootNode(new GetRootNodeOptions(Composed: true)).Should().BeSameAs(doc);
        root.GetRootNode(default).Should().BeSameAs(root);
        host.GetRootNode(default).Should().BeSameAs(doc);
        doc.Contains(inner).Should().BeFalse();
        host.Contains(inner).Should().BeFalse();

        host.RemoveFromParent();

        inner.IsConnected.Should().BeFalse();
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-shadow-including-tree-order", "4.8")]
    public void ShadowIncludingDescendants_visits_each_shadow_tree_just_after_its_host()
    {
        var doc = new Document();
        var top = doc.CreateElement("section");
        var host = Named(doc, "div", "host");
        var light = Named(doc, "i", "light");
        var after = Named(doc, "b", "after");
        top.AppendChild(host);
        top.AppendChild(after);
        host.AppendChild(light);
        var root = host.AttachShadow(Open with { Mode = ShadowRootMode.Closed });
        var innerHost = Named(doc, "p", "inner-host");
        var sibling = Named(doc, "u", "sibling");
        root.AppendChild(innerHost);
        root.AppendChild(sibling);
        var innerRoot = innerHost.AttachShadow(Open);
        var deep = Named(doc, "em", "deep");
        innerRoot.AppendChild(deep);

        top.ShadowIncludingDescendants().Should().Equal(
            host, root, innerHost, innerRoot, deep, sibling, light, after);
        top.Descendants().Should().Equal(host, light, after);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-adopt", "4.5")]
    public void AdoptNode_moves_a_shadow_tree_with_its_host_and_rejects_a_shadow_root()
    {
        var doc = new Document();
        var other = new Document();
        var host = doc.CreateElement("div");
        var root = host.AttachShadow(Open);
        var inner = doc.CreateElement("p");
        var text = doc.CreateTextNode("t");
        root.AppendChild(inner);
        inner.AppendChild(text);
        var nested = inner.AttachShadow(Open);

        other.AdoptNode(host);

        new Node[] { host, root, inner, text, nested }.Should().OnlyContain(n => ReferenceEquals(n.OwnerDocument, other));

        var act = () => doc.AdoptNode(root);

        act.Should().Throw<DomException>().Which.Name.Should().Be("HierarchyRequestError");
        root.OwnerDocument.Should().BeSameAs(other);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-clonenode", "4.4")]
    public void CloneNode_rejects_a_shadow_root_and_leaves_a_host_clone_without_one()
    {
        var doc = new Document();
        var host = doc.CreateElement("div");
        host.AppendChild(doc.CreateElement("i"));
        var root = host.AttachShadow(Open);
        root.AppendChild(doc.CreateElement("p"));

        var shallow = () => root.CloneNode(false);
        var deep = () => root.CloneNode(true);
        var range = () => NodeClone.Deep(root);

        shallow.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
        deep.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
        range.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");

        var copy = (Element)host.CloneNode(true);

        copy.ShadowRoot.Should().BeNull();
        copy.ChildNodes.Should().ContainSingle();
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-ensure-pre-insertion-validity", "4.2.3")]
    public void A_host_including_ancestor_cannot_be_inserted_into_its_shadow_tree()
    {
        var doc = new Document();
        var outer = doc.CreateElement("section");
        var host = doc.CreateElement("div");
        outer.AppendChild(host);
        var root = host.AttachShadow(Open);
        var inner = doc.CreateElement("p");
        root.AppendChild(inner);

        var intoRoot = () => root.PreAppend(host);
        var intoInner = () => inner.PreAppend(outer);
        var lowLevel = () => inner.AppendChild(outer);
        var replace = () => root.PreReplace(outer, inner);

        intoRoot.Should().Throw<DomException>().Which.Name.Should().Be("HierarchyRequestError");
        intoInner.Should().Throw<DomException>().Which.Name.Should().Be("HierarchyRequestError");
        lowLevel.Should().Throw<DomException>().Which.Name.Should().Be("HierarchyRequestError");
        replace.Should().Throw<DomException>().Which.Name.Should().Be("HierarchyRequestError");
        host.ParentNode.Should().BeSameAs(outer);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "4.2.3")]
    public void Appending_a_shadow_root_moves_its_children_like_any_fragment()
    {
        var doc = new Document();
        var host = doc.CreateElement("div");
        var root = host.AttachShadow(Open);
        var inner = doc.CreateElement("p");
        root.AppendChild(inner);
        var target = doc.CreateElement("section");

        target.AppendChild(root);

        target.FirstChild.Should().BeSameAs(inner);
        root.FirstChild.Should().BeNull();
        host.ShadowRoot.Should().BeSameAs(root);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-attach-a-shadow-root", "4.9")]
    public void Attaching_a_root_and_changing_a_shadow_tree_advance_the_document_versions()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var host = doc.CreateElement("div");
        html.AppendChild(host);
        var light = doc.CreateElement("i");
        host.AppendChild(light);
        doc.RecordLayoutMutations = true;
        doc.DrainLayoutMutations();
        var mutation = doc.MutationVersion;
        var layout = doc.LayoutInvalidationVersion;

        var root = host.AttachShadow(Open);

        doc.MutationVersion.Should().BeGreaterThan(mutation);
        doc.LayoutInvalidationVersion.Should().BeGreaterThan(layout);
        doc.DrainLayoutMutations().Should().Contain(m => ReferenceEquals(m.Target, host));

        mutation = doc.MutationVersion;
        layout = doc.LayoutInvalidationVersion;
        root.AppendChild(doc.CreateTextNode("shadow text"));

        doc.MutationVersion.Should().BeGreaterThan(mutation);
        doc.LayoutInvalidationVersion.Should().BeGreaterThan(layout);
        doc.DrainLayoutMutations().Should().Contain(m => ReferenceEquals(m.Target, root));

        layout = doc.LayoutInvalidationVersion;
        light.SetAttribute("slot", "named");

        doc.LayoutInvalidationVersion.Should().BeGreaterThan(layout);
        doc.DrainLayoutMutations().Should().Contain(m => ReferenceEquals(m.Target, host));
    }

    private static Element Named(Document doc, string tag, string id)
    {
        var element = doc.CreateElement(tag);
        element.Id = id;
        return element;
    }
}
