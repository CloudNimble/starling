// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;

namespace Starling.Dom.Tests;

/// <summary>The per-document index that lets a named-property lookup reject a
/// name without walking the tree.</summary>
[TestClass]
public sealed class DocumentNamedElementsTests
{
    [TestMethod]
    public void The_index_follows_insertion_removal_attributes_and_adoption()
    {
        var first = NewDocument();
        var second = NewDocument();
        first.MayHaveNamedElement("x").Should().BeFalse();

        var element = first.CreateElement("img");
        element.Id = "x";
        element.SetAttribute("name", "n");
        first.Body!.AppendChild(element);
        (first.MayHaveNamedElement("x"), first.MayHaveNamedElement("n")).Should().Be((true, true));

        element.Id = "y";
        (first.MayHaveNamedElement("x"), first.MayHaveNamedElement("y")).Should().Be((false, true));

        second.Body!.AppendChild(element);
        (first.MayHaveNamedElement("y"), second.MayHaveNamedElement("y"), second.MayHaveNamedElement("n")).Should().Be((false, true, true));

        element.RemoveAttribute("name");
        second.MayHaveNamedElement("n").Should().BeFalse();
        element.RemoveFromParent();
        second.MayHaveNamedElement("y").Should().BeFalse();
    }

    [TestMethod]
    public void Shadow_trees_and_detached_subtrees_are_not_indexed()
    {
        var document = NewDocument();
        document.MayHaveNamedElement("warm").Should().BeFalse();
        var host = document.CreateElement("div");
        document.Body!.AppendChild(host);
        var shadow = host.AttachShadow(new ShadowRootInit { Mode = ShadowRootMode.Open, DelegatesFocus = false, SlotAssignment = SlotAssignmentMode.Named, Clonable = false, Serializable = false });
        var inShadow = document.CreateElement("span");
        inShadow.Id = "s";
        shadow.AppendChild(inShadow);
        var detached = document.CreateElement("div");
        var child = document.CreateElement("span");
        child.Id = "d";
        detached.AppendChild(child);

        (document.MayHaveNamedElement("s"), document.MayHaveNamedElement("d")).Should().Be((false, false));

        document.Body.AppendChild(detached);
        document.MayHaveNamedElement("d").Should().BeTrue();
    }

    [TestMethod]
    public void A_name_shared_by_many_elements_stays_until_the_last_one_leaves()
    {
        var document = NewDocument();
        document.MayHaveNamedElement("same").Should().BeFalse();
        var elements = new List<Element>();
        for (var i = 0; i < 3; i++)
        {
            var element = document.CreateElement("form");
            element.SetAttribute("name", "same");
            element.Id = "same";
            document.Body!.AppendChild(element);
            elements.Add(element);
        }

        for (var i = 0; i < 2; i++)
        {
            elements[i].RemoveFromParent();
            document.MayHaveNamedElement("same").Should().BeTrue();
        }

        elements[2].RemoveAttribute("id");
        document.MayHaveNamedElement("same").Should().BeTrue();
        elements[2].RemoveAttribute("name");
        document.MayHaveNamedElement("same").Should().BeFalse();
    }

    private static Document NewDocument()
    {
        var document = new Document();
        var html = document.AppendChild(document.CreateElement("html"));
        html.AppendChild(document.CreateElement("body"));
        return document;
    }
}
