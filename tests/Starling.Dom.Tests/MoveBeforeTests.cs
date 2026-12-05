// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;

namespace Starling.Dom.Tests;

/// <summary>DOM §4.2.3 "move", reached through <see cref="Node.MoveBefore"/>.</summary>
[TestClass]
public sealed class MoveBeforeTests
{
    private static (Document Doc, Element A, Element B) MakeTree()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var a = doc.CreateElement("div");
        var b = doc.CreateElement("div");
        html.AppendChild(a);
        html.AppendChild(b);
        return (doc, a, b);
    }

    [TestMethod]
    public void Move_relinks_the_node_and_never_runs_connection_steps()
    {
        var (doc, a, b) = MakeTree();
        var moved = doc.CreateElement("span");
        var kept = doc.CreateElement("i");
        a.AppendChild(moved);
        b.AppendChild(kept);
        var connected = 0;
        doc.NodeConnected = _ => connected++;

        b.MoveBefore(moved, kept);

        a.FirstChild.Should().BeNull();
        b.FirstChild.Should().BeSameAs(moved);
        moved.NextSibling.Should().BeSameAs(kept);
        moved.ParentNode.Should().BeSameAs(b);
        connected.Should().Be(0);
    }

    [TestMethod]
    public void Move_reports_one_removal_then_one_insertion()
    {
        var (doc, a, b) = MakeTree();
        var moved = doc.CreateElement("span");
        a.AppendChild(moved);
        var records = new List<(Node Target, bool Added)>();
        doc.ChildListMutated = (target, added, removed, _, _) => records.Add((target, added is { Count: > 0 }));

        b.MoveBefore(moved, null);

        records.Should().Equal((a, false), (b, true));
    }

    [TestMethod]
    public void Move_into_a_detached_tree_or_a_descendant_throws()
    {
        var (doc, a, _) = MakeTree();
        var child = doc.CreateElement("p");
        a.AppendChild(child);
        var detached = doc.CreateElement("div");

        var across = () => detached.MoveBefore(child, null);
        var inward = () => child.MoveBefore(a, null);
        var strayReference = () => a.MoveBefore(child, detached);

        across.Should().Throw<DomException>().Which.Name.Should().Be("HierarchyRequestError");
        inward.Should().Throw<DomException>().Which.Name.Should().Be("HierarchyRequestError");
        strayReference.Should().Throw<DomException>().Which.Name.Should().Be("NotFoundError");
        child.ParentNode.Should().BeSameAs(a);
    }
}
