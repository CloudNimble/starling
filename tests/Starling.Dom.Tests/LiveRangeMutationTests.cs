// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Dom.Tests;

/// <summary>
/// Live range boundary points follow child insertion and removal in their
/// container.
/// </summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#concept-live-range", "5.5")]
public sealed class LiveRangeMutationTests
{
    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "insert")]
    public void Inserting_before_a_boundary_moves_it_by_one()
    {
        var (doc, parent, children) = ParentWithChildren(3);
        var range = new DomRange(doc);
        range.SetStart(parent, 1);
        range.SetEnd(parent, 3);

        parent.InsertBefore(doc.CreateElement("p"), children[0]);

        range.StartOffset.Should().Be(2);
        range.EndOffset.Should().Be(4);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "insert")]
    public void Inserting_at_a_boundary_leaves_it_in_place()
    {
        var (doc, parent, children) = ParentWithChildren(3);
        var range = new DomRange(doc);
        range.SetStart(parent, 1);
        range.SetEnd(parent, 2);

        // The new node lands at index 1: the start offset is not greater than
        // the index and stays, the end offset is greater and moves.
        parent.InsertBefore(doc.CreateElement("p"), children[1]);

        range.StartOffset.Should().Be(1);
        range.EndOffset.Should().Be(3);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "insert")]
    public void Appending_leaves_a_boundary_at_the_end_in_place()
    {
        var (doc, parent, _) = ParentWithChildren(3);
        var range = new DomRange(doc);
        range.SetStart(parent, 1);
        range.SetEnd(parent, 3);

        parent.AppendChild(doc.CreateElement("p"));

        range.StartOffset.Should().Be(1);
        range.EndOffset.Should().Be(3);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-insert", "insert")]
    public void Inserting_a_fragment_moves_a_later_boundary_by_its_child_count()
    {
        var (doc, parent, children) = ParentWithChildren(3);
        var range = new DomRange(doc);
        range.SetStart(parent, 2);
        range.SetEnd(parent, 3);
        var fragment = doc.CreateDocumentFragment();
        fragment.AppendChild(doc.CreateElement("p"));
        fragment.AppendChild(doc.CreateElement("p"));

        parent.InsertBefore(fragment, children[1]);

        range.StartOffset.Should().Be(4);
        range.EndOffset.Should().Be(5);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-remove", "remove")]
    public void Removing_before_a_boundary_moves_it_back_by_one()
    {
        var (doc, parent, children) = ParentWithChildren(3);
        var range = new DomRange(doc);
        range.SetStart(parent, 2);
        range.SetEnd(parent, 3);

        parent.RemoveChild(children[0]);

        range.StartOffset.Should().Be(1);
        range.EndOffset.Should().Be(2);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-remove", "remove")]
    public void Removing_the_container_of_a_boundary_moves_it_to_the_parent()
    {
        var (doc, parent, children) = ParentWithChildren(3);
        var text = doc.CreateTextNode("abc");
        children[1].AppendChild(text);
        var range = new DomRange(doc);
        range.SetStart(text, 1);
        range.SetEnd(text, 2);

        parent.RemoveChild(children[1]);

        range.StartContainer.Should().BeSameAs(parent);
        range.StartOffset.Should().Be(1);
        range.EndContainer.Should().BeSameAs(parent);
        range.EndOffset.Should().Be(1);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-cd-replace", "replace data")]
    public void Replacing_data_shifts_a_boundary_after_the_replaced_span()
    {
        var (doc, text) = TextInDiv("abcdef");
        var range = new DomRange(doc);
        range.SetStart(text, 4);
        range.SetEnd(text, 5);

        text.ReplaceData(1, 2, "WXYZ");

        range.StartOffset.Should().Be(6);
        range.EndOffset.Should().Be(7);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-cd-replace", "replace data")]
    public void Deleting_data_moves_a_boundary_inside_the_span_to_its_start()
    {
        var (doc, text) = TextInDiv("abcdef");
        var range = new DomRange(doc);
        range.SetStart(text, 2);
        range.SetEnd(text, 6);

        text.DeleteData(1, 3);

        range.StartOffset.Should().Be(1);
        range.EndOffset.Should().Be(3);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-characterdata-data", "data")]
    public void Setting_data_to_the_same_value_moves_boundaries_to_zero()
    {
        var (doc, text) = TextInDiv("abcdef");
        var range = new DomRange(doc);
        range.SetStart(text, 2);
        range.SetEnd(text, 4);

        text.Data = "abcdef";

        range.StartOffset.Should().Be(0);
        range.EndOffset.Should().Be(0);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-text-split", "split a Text node")]
    public void Splitting_text_moves_a_later_boundary_into_the_new_node()
    {
        var (doc, text) = TextInDiv("abcdef");
        var parent = text.ParentNode!;
        var range = new DomRange(doc);
        range.SetStart(text, 4);
        range.SetEnd(parent, 1);

        var tail = text.SplitText(3);

        range.StartContainer.Should().BeSameAs(tail);
        range.StartOffset.Should().Be(1);
        range.EndContainer.Should().BeSameAs(parent);
        range.EndOffset.Should().Be(2);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-node-normalize", "normalize")]
    public void Normalizing_keeps_a_boundary_in_the_merged_text()
    {
        var (doc, text) = TextInDiv("abc");
        var parent = text.ParentNode!;
        var second = doc.CreateTextNode("def");
        parent.AppendChild(second);
        var range = new DomRange(doc);
        range.SetStart(text, 2);
        range.SetEnd(second, 1);

        parent.Normalize();

        range.StartContainer.Should().BeSameAs(text);
        range.StartOffset.Should().Be(2);
        range.EndContainer.Should().BeSameAs(text);
        range.EndOffset.Should().Be(4);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-range-surroundcontents", "surroundContents")]
    public void Surrounding_with_a_text_node_inserts_it_then_throws()
    {
        var (doc, text) = TextInDiv("abcdef");
        var range = new DomRange(doc);
        range.SetStart(text, 1);
        range.SetEnd(text, 3);

        var act = () => range.SurroundContents(doc.CreateTextNode("x"));

        // The contents are extracted and the new parent inserted before
        // appending the contents to a Text node throws.
        act.Should().Throw<Exception>().Which.Should().Match<Exception>(e => DomErrorName(e) == "HierarchyRequestError");
        text.ParentNode!.TextContent.Should().Be("axdef");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-range-surroundcontents", "surroundContents")]
    public void Surrounding_a_partially_selected_comment_throws_invalid_state()
    {
        var (doc, text) = TextInDiv("abc");
        var parent = text.ParentNode!;
        var comment = doc.CreateComment("xyz");
        parent.AppendChild(comment);
        var range = new DomRange(doc);
        range.SetStart(comment, 1);
        range.SetEnd(parent, 2);

        var act = () => range.SurroundContents(doc.CreateElement("b"));

        act.Should().Throw<Exception>().Which.Should().Match<Exception>(e => DomErrorName(e) == "InvalidStateError");
        comment.Data.Should().Be("xyz");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-range-insert", "insert")]
    public void Inserting_text_into_a_document_throws_hierarchy_request()
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var range = new DomRange(doc);

        var act = () => range.InsertNode(doc.CreateTextNode("x"));

        act.Should().Throw<Exception>().Which.Should().Match<Exception>(e => DomErrorName(e) == "HierarchyRequestError");
        doc.ChildNodes.Should().ContainSingle();
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-node-remove", "remove")]
    public void A_range_follows_its_container_into_another_document()
    {
        var doc = new Document();
        var container = doc.CreateElement("div");
        var child = doc.CreateElement("span");
        container.AppendChild(child);
        var range = new DomRange(doc);
        range.SelectNodeContents(container);
        var other = new Document();
        other.AppendChild(container);

        container.RemoveChild(child);

        range.StartOffset.Should().Be(0);
        range.EndOffset.Should().Be(0);
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-cd-replace", "replace data")]
    public void A_range_set_into_another_document_follows_its_data()
    {
        var doc = new Document();
        var (_, text) = TextInDiv("abcdef");
        var range = new DomRange(doc);
        range.SetStart(text, 4);
        range.SetEnd(text, 5);

        text.InsertData(0, "XY");

        range.StartOffset.Should().Be(6);
        range.EndOffset.Should().Be(7);
    }

    private static string? DomErrorName(Exception e) => e switch
    {
        DomException d => d.Name,
        DomRangeException r => r.DomName,
        _ => null,
    };

    private static (Document Doc, Text Text) TextInDiv(string data)
    {
        var doc = new Document();
        var parent = doc.CreateElement("div");
        doc.AppendChild(parent);
        var text = doc.CreateTextNode(data);
        parent.AppendChild(text);
        return (doc, text);
    }

    private static (Document Doc, Element Parent, Element[] Children) ParentWithChildren(int count)
    {
        var doc = new Document();
        var parent = doc.CreateElement("div");
        doc.AppendChild(parent);
        var children = new Element[count];
        for (var i = 0; i < count; i++)
        {
            children[i] = doc.CreateElement("span");
            parent.AppendChild(children[i]);
        }

        return (doc, parent, children);
    }
}
