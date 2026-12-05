// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.XPath;

namespace Starling.Dom.Tests;

/// <summary>Page scripts control both the expression text and the tree depth. A .NET stack
/// overflow ends the host process, so neither may make the engine recurse without bound.</summary>
[TestClass]
public sealed class XPathDepthTests
{
    private const int Huge = 200_000;

    private static XPathResult Evaluate(string expression, Node context, int type = XPathResult.AnyType) =>
        XPathExpression.Compile(expression, null).Evaluate(context, type, null);

    [TestMethod]
    [DataRow("paren")]
    [DataRow("predicate")]
    [DataRow("function")]
    public void Deeply_nested_expressions_throw_syntax_error(string shape)
    {
        string expression = shape switch
        {
            "paren" => new string('(', Huge) + "1" + new string(')', Huge),
            "predicate" => string.Concat(Enumerable.Repeat("a[", Huge)) + "1" + new string(']', Huge),
            _ => string.Concat(Enumerable.Repeat("not(", Huge)) + "1" + new string(')', Huge),
        };

        var act = () => XPathExpression.Compile(expression, null);

        act.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
    }

    [TestMethod]
    public void Long_unary_minus_runs_keep_the_sign_rule()
    {
        var document = new Document();

        Evaluate(new string('-', Huge) + "1", document).NumberValue.Should().Be(1);
        Evaluate(new string('-', Huge + 1) + "1", document).NumberValue.Should().Be(-1);
        Evaluate("--'2'", document).NumberValue.Should().Be(2);
    }

    [TestMethod]
    public void Long_operator_chains_evaluate_in_full()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "a", null);
        var root = document.DocumentElement!;

        Evaluate(string.Join("+", Enumerable.Repeat("1", Huge)), document).NumberValue.Should().Be(Huge);
        Evaluate(string.Join(" - ", Enumerable.Repeat("1", Huge)), document).NumberValue.Should().Be(2 - Huge);
        Evaluate(string.Join(" or ", Enumerable.Repeat("false()", Huge)) + " or true()", document).BooleanValue.Should().BeTrue();
        Evaluate(string.Join(" and ", Enumerable.Repeat("true()", Huge)), document).BooleanValue.Should().BeTrue();
        Evaluate(string.Join(" = ", Enumerable.Repeat("1", Huge)), document).BooleanValue.Should().BeTrue();
        Evaluate(string.Join("|", Enumerable.Repeat("a", Huge)), document, XPathResult.OrderedNodeSnapshotType).SnapshotLength.Should().Be(1);
        Evaluate("/" + string.Join("/", Enumerable.Repeat("a", Huge)), root, XPathResult.OrderedNodeSnapshotType).SnapshotLength.Should().Be(0);
        Evaluate(string.Join("/", Enumerable.Repeat(".", Huge)), root, XPathResult.FirstOrderedNodeType).SingleNodeValue.Should().BeSameAs(root);
    }

    [TestMethod]
    public void Deep_trees_evaluate_without_recursing_per_level()
    {
        const int depth = 100_000;
        var document = new DomImplementation(new Document()).CreateDocument(null, "", null);
        var leaf = document.CreateElementNS(null, "e");
        leaf.SetAttribute("id", "leaf");
        Link(leaf, document.CreateTextNode("x"));
        var top = Chain(document, depth - 1, leaf);
        top.SetAttribute("id", "top");
        Link(document, top);

        Evaluate("count(//*)", document).NumberValue.Should().Be(depth);
        Evaluate("//*", document, XPathResult.OrderedNodeSnapshotType).SnapshotLength.Should().Be(depth);
        Evaluate("string(/)", document).StringValue.Should().Be("x");
        Evaluate("count(//node())", document).NumberValue.Should().Be(depth + 1);
        Evaluate("count(id('leaf')/ancestor::*)", document).NumberValue.Should().Be(depth - 1);
        Evaluate("count(id('leaf')/preceding::node())", document).NumberValue.Should().Be(0);
        Evaluate("count(//text()/preceding::node())", document).NumberValue.Should().Be(0);
        Evaluate("count(/*/following::node())", document).NumberValue.Should().Be(0);
        Evaluate("count(//@id | //text())", document).NumberValue.Should().Be(3);
        Evaluate("id('leaf')/ancestor::*[last()] = /*", document).BooleanValue.Should().BeTrue();
    }

    [TestMethod]
    public void Preceding_axis_walks_a_deep_earlier_subtree()
    {
        const int depth = 100_000;
        var document = new DomImplementation(new Document()).CreateDocument(null, "", null);
        var root = document.CreateElementNS(null, "r");
        var chain = Chain(document, depth, document.CreateTextNode("x"));
        var after = document.CreateElementNS(null, "after");
        Link(root, chain, after);
        Link(document, root);

        Evaluate("count(preceding::node())", after).NumberValue.Should().Be(depth + 1);
        Evaluate("name(preceding::node()[last()])", after).StringValue.Should().Be("e");
        Evaluate("count(//e | //after)", document).NumberValue.Should().Be(depth + 1);
    }

    // Public insertion visits the inserted subtree or the parent's ancestors on every call, so a
    // chain this deep would take minutes to build through it. The test links the nodes directly.
    private static Element Chain(Document document, int depth, Node leaf)
    {
        Node child = leaf;
        for (int i = 0; i < depth; i++)
        {
            var element = document.CreateElementNS(null, "e");
            Link(element, child);
            child = element;
        }

        return (Element)child;
    }

    private static void Link(Node parent, params Node[] children)
    {
        parent.FirstChild = children[0];
        parent.LastChild = children[^1];
        for (int i = 0; i < children.Length; i++)
        {
            children[i].ParentNode = parent;
            children[i].PreviousSibling = i > 0 ? children[i - 1] : null;
            children[i].NextSibling = i + 1 < children.Length ? children[i + 1] : null;
        }
    }
}
