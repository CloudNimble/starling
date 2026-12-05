// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.XPath;
using Starling.Spec;

namespace Starling.Dom.Tests;

/// <summary>XPath 1.0 over Starling DOM nodes. Location path expectations come from the examples in
/// §2 and §2.5 of the Recommendation, run against <see cref="ChapterDocument"/>.</summary>
[TestClass]
[Spec("xpath", "https://www.w3.org/TR/xpath-10/", "XPath 1.0")]
public sealed class XPathEngineTests
{
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    /// <summary>
    /// An XML document. Each element has a test label that is not part of the document:
    /// <code>
    /// doc
    ///   chapter c1 [id=c1]: title t1, para p1..p6 (p2 has no type, others type=warning),
    ///                       section s1 (title t2, para p7), section s2 [lang=en] (para p8)
    ///   chapter c2 [id=c2 lang=fr]: title t3 "Introduction", para p9, olist o1 (item i1, item i2)
    ///   chapter c3 [id=c3]: para p10
    ///   chapter c4 [id=c4]: title t4
    ///   chapter c5 [id=c5]: title t5, section s3, section s4 (para p11)
    ///   employee e1 [secretary=Ann assistant=Bob], employee e2 [secretary=Cy]
    /// </code>
    /// </summary>
    private sealed class ChapterDocument
    {
        private readonly Dictionary<Node, string> _labels = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, Node> _byLabel = new(StringComparer.Ordinal);

        public ChapterDocument()
        {
            Document = new DomImplementation(new Document()).CreateDocument(null, "", null);
            var doc = El("doc", "doc",
                El("chapter", "c1", ("id", "c1"),
                    El("title", "t1", "Chapter One"),
                    El("para", "p1", ("type", "warning"), "w1"),
                    El("para", "p2", "plain"),
                    El("para", "p3", ("type", "warning"), "w2"),
                    El("para", "p4", ("type", "warning"), "w3"),
                    El("para", "p5", ("type", "warning"), "w4"),
                    El("para", "p6", ("type", "warning"), "w5"),
                    El("section", "s1", El("title", "t2", "S1"), El("para", "p7", "deep")),
                    El("section", "s2", ("lang", "en"), El("para", "p8", "deeper"))),
                El("chapter", "c2", ("id", "c2"), ("lang", "fr"),
                    El("title", "t3", "Introduction"),
                    El("para", "p9", "intro"),
                    El("olist", "o1", El("item", "i1", "one"), El("item", "i2", "two"))),
                El("chapter", "c3", ("id", "c3"), El("para", "p10", "untitled")),
                El("chapter", "c4", ("id", "c4"), El("title", "t4", "Four")),
                El("chapter", "c5", ("id", "c5"),
                    El("title", "t5", "Five"),
                    El("section", "s3"),
                    El("section", "s4", El("para", "p11", "last"))),
                El("employee", "e1", ("secretary", "Ann"), ("assistant", "Bob")),
                El("employee", "e2", ("secretary", "Cy")));
            Document.AppendChild(doc);
            _labels[Document] = "/";
        }

        public Document Document { get; }

        public Node this[string label] => _byLabel[label];

        public string Label(Node node) => node switch
        {
            AttrNode attr => $"@{attr.Name}={attr.Value}",
            Text text => $"'{text.Data}'",
            _ => _labels[node],
        };

        public string[] Select(string expression, string context = "/") => Select(expression, Context(context));

        public string[] Select(string expression, Node context)
        {
            var result = XPathExpression.Compile(expression, null).Evaluate(context, XPathResult.OrderedNodeSnapshotType, null);
            var labels = new string[result.SnapshotLength];
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = Label(result.SnapshotItem(i)!);
            }

            return labels;
        }

        private Node Context(string label) => label == "/" ? Document : _byLabel[label];

        private Element El(string name, string label, params object[] content)
        {
            var element = Document.CreateElementNS(null, name);
            foreach (var item in content)
            {
                switch (item)
                {
                    case (string attribute, string value):
                        element.SetAttribute(attribute, value);
                        break;
                    case string text:
                        element.AppendChild(Document.CreateTextNode(text));
                        break;
                    case Node child:
                        element.AppendChild(child);
                        break;
                }
            }

            _labels[element] = label;
            _byLabel[label] = element;
            return element;
        }
    }

    private static XPathResult Evaluate(string expression, Node context, int type = XPathResult.AnyType, Func<string, string?>? resolver = null) =>
        XPathExpression.Compile(expression, resolver).Evaluate(context, type, null);

    private static string EvaluateString(string expression) =>
        Evaluate(expression, new Document(), XPathResult.StringType).StringValue;

    private static double EvaluateNumber(string expression) =>
        Evaluate(expression, new Document(), XPathResult.NumberType).NumberValue;

    private static bool EvaluateBoolean(string expression, Node? context = null) =>
        Evaluate(expression, context ?? new Document(), XPathResult.BooleanType).BooleanValue;

    // ---- §2.5 abbreviated syntax examples -----------------------------------------------

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#path-abbrev", "2.5 Abbreviated Syntax")]
    [DataRow("para", "c1", new[] { "p1", "p2", "p3", "p4", "p5", "p6" })]
    [DataRow("*", "c1", new[] { "t1", "p1", "p2", "p3", "p4", "p5", "p6", "s1", "s2" })]
    [DataRow("text()", "t1", new[] { "'Chapter One'" })]
    [DataRow("@id", "c2", new[] { "@id=c2" })]
    [DataRow("@*", "c2", new[] { "@id=c2", "@lang=fr" })]
    [DataRow("para[1]", "c1", new[] { "p1" })]
    [DataRow("para[last()]", "c1", new[] { "p6" })]
    [DataRow("*/para", "doc", new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p9", "p10" })]
    [DataRow("/doc/chapter[5]/section[2]", "p1", new[] { "s4" })]
    [DataRow("chapter//para", "doc", new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "p10", "p11" })]
    [DataRow("//para", "i1", new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "p10", "p11" })]
    [DataRow("//olist/item", "/", new[] { "i1", "i2" })]
    [DataRow(".", "c1", new[] { "c1" })]
    [DataRow(".//para", "c1", new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8" })]
    [DataRow("..", "p1", new[] { "c1" })]
    [DataRow("../@lang", "p9", new[] { "@lang=fr" })]
    [DataRow("para[@type=\"warning\"]", "c1", new[] { "p1", "p3", "p4", "p5", "p6" })]
    [DataRow("para[@type=\"warning\"][5]", "c1", new[] { "p6" })]
    [DataRow("para[5][@type=\"warning\"]", "c1", new[] { "p5" })]
    [DataRow("chapter[title=\"Introduction\"]", "doc", new[] { "c2" })]
    [DataRow("chapter[title]", "doc", new[] { "c1", "c2", "c4", "c5" })]
    [DataRow("employee[@secretary and @assistant]", "doc", new[] { "e1" })]
    public void Abbreviated_location_paths_select_the_recommendation_examples(string expression, string context, string[] expected)
    {
        new ChapterDocument().Select(expression, context).Should().Equal(expected);
    }

    // ---- §2 unabbreviated location paths and the thirteen axes ---------------------------

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#location-paths", "2 Location Paths")]
    [DataRow("child::para", "c1", new[] { "p1", "p2", "p3", "p4", "p5", "p6" })]
    [DataRow("child::text()", "p2", new[] { "'plain'" })]
    [DataRow("child::node()", "s1", new[] { "t2", "p7" })]
    [DataRow("attribute::secretary", "e1", new[] { "@secretary=Ann" })]
    [DataRow("descendant::para", "s1", new[] { "p7" })]
    [DataRow("ancestor::chapter", "p7", new[] { "c1" })]
    [DataRow("ancestor-or-self::*", "p7", new[] { "doc", "c1", "s1", "p7" })]
    [DataRow("descendant-or-self::section", "c1", new[] { "s1", "s2" })]
    [DataRow("self::para", "p1", new[] { "p1" })]
    [DataRow("self::para", "t1", new string[0])]
    [DataRow("child::chapter/descendant::para", "doc", new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "p10", "p11" })]
    [DataRow("child::*/child::para", "doc", new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p9", "p10" })]
    [DataRow("/descendant::para", "p3", new[] { "p1", "p2", "p3", "p4", "p5", "p6", "p7", "p8", "p9", "p10", "p11" })]
    [DataRow("/descendant::olist/child::item", "p3", new[] { "i1", "i2" })]
    [DataRow("child::para[position()=1]", "c1", new[] { "p1" })]
    [DataRow("child::para[position()=last()-1]", "c1", new[] { "p5" })]
    [DataRow("child::para[position()>1]", "c2", new string[0])]
    [DataRow("following-sibling::chapter[position()=1]", "c1", new[] { "c2" })]
    [DataRow("preceding-sibling::chapter[position()=1]", "c3", new[] { "c2" })]
    [DataRow("/descendant::para[1]", "doc", new[] { "p1" })]
    [DataRow("/descendant::para[11]", "doc", new[] { "p11" })]
    [DataRow("/child::doc/child::chapter[position()=5]/child::section[position()=2]", "doc", new[] { "s4" })]
    [DataRow("child::para[attribute::type=\"warning\"][position()=5]", "c1", new[] { "p6" })]
    [DataRow("child::chapter[child::title='Introduction']", "doc", new[] { "c2" })]
    [DataRow("child::*[self::chapter or self::employee][position()=last()]", "doc", new[] { "e2" })]
    [DataRow("following::para", "p8", new[] { "p9", "p10", "p11" })]
    [DataRow("preceding::title", "p9", new[] { "t1", "t2", "t3" })]
    [DataRow("namespace::*", "c1", new string[0])]
    public void Unabbreviated_location_paths_walk_each_axis(string expression, string context, string[] expected)
    {
        new ChapterDocument().Select(expression, context).Should().Equal(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#predicates", "2.4 Predicates")]
    [DataRow("ancestor::*[1]", "p7", new[] { "s1" })]
    [DataRow("ancestor::*[last()]", "p7", new[] { "doc" })]
    [DataRow("preceding-sibling::*[1]", "p3", new[] { "p2" })]
    [DataRow("preceding-sibling::para[2]", "p4", new[] { "p2" })]
    [DataRow("preceding::para[1]", "p9", new[] { "p8" })]
    [DataRow("preceding::*[3]", "p9", new[] { "s2" })]
    [DataRow("following::para[1]", "p8", new[] { "p9" })]
    [DataRow("(preceding::para)[1]", "p9", new[] { "p1" })]
    [DataRow("//para[1]", "doc", new[] { "p1", "p7", "p8", "p9", "p10", "p11" })]
    [DataRow("(//para)[1]", "doc", new[] { "p1" })]
    [DataRow("(//para)[last()]", "doc", new[] { "p11" })]
    public void Predicates_count_proximity_positions_in_axis_order(string expression, string context, string[] expected)
    {
        new ChapterDocument().Select(expression, context).Should().Equal(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#axes", "2.2 Axes")]
    [DataRow("@id/..", "c2", new[] { "c2" })]
    [DataRow("@id/ancestor::*", "c2", new[] { "doc", "c2" })]
    [DataRow("@id/following::*[1]", "c2", new[] { "t3" })]
    [DataRow("@id/preceding::*[1]", "c2", new[] { "p8" })]
    [DataRow("@id/following-sibling::node()", "c2", new string[0])]
    [DataRow("@id/child::node()", "c2", new string[0])]
    [DataRow("@id/self::node()", "c2", new[] { "@id=c2" })]
    public void Attribute_nodes_have_their_element_as_parent_and_no_siblings(string expression, string context, string[] expected)
    {
        new ChapterDocument().Select(expression, context).Should().Equal(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#node-sets", "3.3 Node-sets")]
    public void Union_returns_nodes_in_document_order_with_attributes_after_their_element()
    {
        var doc = new ChapterDocument();

        doc.Select("//olist | //title").Should().Equal("t1", "t2", "t3", "o1", "t4", "t5");
        doc.Select("chapter[1]/title | chapter[1]/@id | chapter[1]", "doc").Should().Equal("c1", "@id=c1", "t1");
        doc.Select("//employee/@* | //chapter[2]/@*").Should().Equal("@id=c2", "@lang=fr", "@secretary=Ann", "@assistant=Bob", "@secretary=Cy");
        doc.Select("//para | //para").Should().HaveCount(11);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#node-sets", "3.3 Node-sets")]
    public void Large_node_sets_from_several_contexts_come_back_in_document_order()
    {
        var doc = new ChapterDocument();

        doc.Select("//node()/..").Should().Equal("/", "doc", "c1", "t1", "p1", "p2", "p3", "p4", "p5", "p6", "s1", "t2", "p7", "s2", "p8",
            "c2", "t3", "p9", "o1", "i1", "i2", "c3", "p10", "c4", "t4", "c5", "t5", "s4", "p11");
        doc.Select("//node()").Should().Equal(doc.Select("/descendant::node()")).And.HaveCount(49);
        doc.Select("//*/ancestor-or-self::*/@*").Should().Equal("@id=c1", "@type=warning", "@type=warning", "@type=warning", "@type=warning", "@type=warning",
            "@lang=en", "@id=c2", "@lang=fr", "@id=c3", "@id=c4", "@id=c5", "@secretary=Ann", "@assistant=Bob", "@secretary=Cy");
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#location-paths", "2 Location Paths")]
    public void Absolute_path_starts_at_the_root_of_a_detached_tree()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "", null);
        var top = document.CreateElementNS(null, "top");
        var child = document.CreateElementNS(null, "child");
        top.AppendChild(child);

        var root = Evaluate("/", child, XPathResult.FirstOrderedNodeType).SingleNodeValue;
        var self = Evaluate("/self::top", child, XPathResult.FirstOrderedNodeType).SingleNodeValue;

        root.Should().BeSameAs(top);
        self.Should().BeSameAs(top);
    }

    // ---- §2.3 node tests -----------------------------------------------------------------

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#node-tests", "2.3 Node Tests")]
    public void Node_type_tests_match_text_cdata_comments_and_processing_instructions()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", null);
        var root = document.DocumentElement!;
        root.AppendChild(document.CreateTextNode("a"));
        root.AppendChild(document.CreateCDataSection("b"));
        root.AppendChild(document.CreateComment("c"));
        root.AppendChild(document.CreateProcessingInstruction("style", "d"));
        root.AppendChild(document.CreateProcessingInstruction("other", "e"));

        Evaluate("count(text())", root).NumberValue.Should().Be(2);
        Evaluate("string(comment())", root).StringValue.Should().Be("c");
        Evaluate("count(processing-instruction())", root).NumberValue.Should().Be(2);
        Evaluate("string(processing-instruction('other'))", root).StringValue.Should().Be("e");
        Evaluate("name(processing-instruction()[1])", root).StringValue.Should().Be("style");
        Evaluate("count(node())", root).NumberValue.Should().Be(5);
        Evaluate("count(*)", root).NumberValue.Should().Be(0);
        Evaluate("string(.)", root).StringValue.Should().Be("ab");
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#node-tests", "2.3 Node Tests")]
    public void Prefixed_name_tests_match_by_resolved_namespace()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", null);
        var root = document.DocumentElement!;
        var item = document.CreateElementNS("urn:x", "x:item");
        item.SetAttributeNS("urn:x", "x:attr", "1");
        item.SetAttribute("plain", "2");
        root.AppendChild(item);
        root.AppendChild(document.CreateElementNS(null, "item"));
        string? Resolve(string prefix) => prefix == "p" ? "urn:x" : null;

        Evaluate("count(p:item)", root, resolver: Resolve).NumberValue.Should().Be(1);
        Evaluate("count(p:*)", root, resolver: Resolve).NumberValue.Should().Be(1);
        Evaluate("count(item)", root).NumberValue.Should().Be(1);
        Evaluate("count(*)", root).NumberValue.Should().Be(2);
        Evaluate("count(*/@p:attr)", root, resolver: Resolve).NumberValue.Should().Be(1);
        Evaluate("count(*/@attr)", root).NumberValue.Should().Be(0);
        Evaluate("count(*/@p:*)", root, resolver: Resolve).NumberValue.Should().Be(1);
        Evaluate("name(*[1])", root).StringValue.Should().Be("x:item");
        Evaluate("local-name(*[1])", root).StringValue.Should().Be("item");
        Evaluate("namespace-uri(*[1])", root).StringValue.Should().Be("urn:x");
        Evaluate("name(*[1]/@*[1])", root).StringValue.Should().Be("x:attr");
        Evaluate("namespace-uri(*[2])", root).StringValue.Should().Be("");
        Evaluate("name()", document).StringValue.Should().Be("");
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#node-tests", "2.3 Node Tests")]
    public void Namespace_declarations_and_document_types_are_not_nodes_in_the_data_model()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", new Document().CreateDocumentType("r"));
        var root = document.DocumentElement!;
        root.SetAttributeNS("http://www.w3.org/2000/xmlns/", "xmlns:x", "urn:x");
        root.SetAttribute("a", "1");

        Evaluate("count(/node())", document).NumberValue.Should().Be(1);
        Evaluate("count(@*)", root).NumberValue.Should().Be(1);
    }

    // ---- HTML documents ------------------------------------------------------------------

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/infrastructure.html#interactions-with-xpath-and-xslt", "Interactions with XPath and XSLT")]
    public void Html_document_unprefixed_name_tests_use_the_html_namespace_and_fold_case_like_browsers()
    {
        var document = Document.CreateHtmlDocument();
        var body = document.Body!;
        var div = document.CreateElement("div");
        div.SetAttribute("id", "main");
        body.AppendChild(div);
        body.AppendChild(document.CreateElementNS(SvgNamespace, "svg"));
        body.AppendChild(document.CreateElementNS(null, "plain"));
        string? Resolve(string prefix) => prefix switch
        {
            "s" => SvgNamespace,
            "h" => Element.HtmlNamespace,
            _ => null,
        };

        Evaluate("count(//div)", document).NumberValue.Should().Be(1);
        Evaluate("count(//DIV)", document).NumberValue.Should().Be(1);
        Evaluate("count(//h:div)", document, resolver: Resolve).NumberValue.Should().Be(1);
        Evaluate("count(//h:DIV)", document, resolver: Resolve).NumberValue.Should().Be(0);
        Evaluate("count(//svg)", document).NumberValue.Should().Be(0);
        Evaluate("count(//s:svg)", document, resolver: Resolve).NumberValue.Should().Be(1);
        Evaluate("count(//plain)", document).NumberValue.Should().Be(0);
        Evaluate("count(//div/@id)", document).NumberValue.Should().Be(1);
        Evaluate("count(//div/@ID)", document).NumberValue.Should().Be(0);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/infrastructure.html#interactions-with-xpath-and-xslt", "Interactions with XPath and XSLT")]
    public void Xml_document_name_tests_are_case_sensitive_with_a_null_default_namespace()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", null);
        var root = document.DocumentElement!;
        root.AppendChild(document.CreateElementNS(null, "Item"));
        root.AppendChild(document.CreateElementNS(Element.HtmlNamespace, "div"));

        Evaluate("count(Item)", root).NumberValue.Should().Be(1);
        Evaluate("count(item)", root).NumberValue.Should().Be(0);
        Evaluate("count(div)", root).NumberValue.Should().Be(0);
    }

    // ---- §3.4 booleans and comparisons ---------------------------------------------------

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#booleans", "3.4 Booleans")]
    [DataRow("1 = '1'", true)]
    [DataRow("1 = '1.0'", true)]
    [DataRow("'1' = '1.0'", false)]
    [DataRow("true() = 'false'", true)]
    [DataRow("false() = ''", true)]
    [DataRow("0 = false()", true)]
    [DataRow("'abc' < 'abd'", false)]
    [DataRow("'2' < '10'", true)]
    [DataRow("0 div 0 = 0 div 0", false)]
    [DataRow("0 div 0 != 0 div 0", true)]
    [DataRow("1 < 2 < 3", true)]
    [DataRow("3 > 2 > 1", false)]
    [DataRow("1 = 1 and 2 = 3 or 4 = 4", true)]
    public void Comparisons_of_non_node_sets_convert_by_operand_type(string expression, bool expected)
    {
        EvaluateBoolean(expression).Should().Be(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#booleans", "3.4 Booleans")]
    [DataRow("//para = 'intro'", true)]
    [DataRow("//para != 'intro'", true)]
    [DataRow("//title = 'Missing'", false)]
    [DataRow("//nothing = 'x'", false)]
    [DataRow("//nothing != 'x'", false)]
    [DataRow("//nothing = false()", true)]
    [DataRow("//para = true()", true)]
    [DataRow("//employee/@secretary = 'Cy'", true)]
    [DataRow("'Cy' = //employee/@secretary", true)]
    [DataRow("//title = //para", false)]
    [DataRow("//chapter/@id = //chapter[3]/@id", true)]
    [DataRow("//chapter/@id != //chapter/@id", true)]
    [DataRow("//item = 'two'", true)]
    [DataRow("count(//chapter) > //nothing", false)]
    [DataRow("//chapter[1]/para < 1", false)]
    [DataRow("2 > //olist/item", false)]
    public void Comparisons_with_node_sets_hold_when_any_node_compares_true(string expression, bool expected)
    {
        EvaluateBoolean(expression, new ChapterDocument().Document).Should().Be(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#booleans", "3.4 Booleans")]
    public void Relational_comparison_of_node_sets_compares_numbers()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", null);
        var root = document.DocumentElement!;
        foreach (var value in new[] { "5", "10", "x" })
        {
            var n = document.CreateElementNS(null, "n");
            n.AppendChild(document.CreateTextNode(value));
            root.AppendChild(n);
        }

        EvaluateBoolean("n > 9", root).Should().BeTrue();
        EvaluateBoolean("n < 5", root).Should().BeFalse();
        EvaluateBoolean("n >= '10'", root).Should().BeTrue();
        EvaluateBoolean("n[1] < n[2]", root).Should().BeTrue();
        EvaluateBoolean("n = 10.0", root).Should().BeTrue();
        EvaluateBoolean("n = '10.0'", root).Should().BeFalse();
    }

    // ---- §3.5 numbers and §3.7 lexical structure -----------------------------------------

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#numbers", "3.5 Numbers")]
    [DataRow("5 mod 2", 1d)]
    [DataRow("5 mod -2", 1d)]
    [DataRow("-5 mod 2", -1d)]
    [DataRow("-5 mod -2", -1d)]
    [DataRow("3 div 2", 1.5d)]
    [DataRow("2*3", 6d)]
    [DataRow("2 - -3", 5d)]
    [DataRow("--3", 3d)]
    [DataRow("1 + 2 * 3 - 4 div 2", 5d)]
    [DataRow(".5 + 1.", 1.5d)]
    public void Arithmetic_follows_ieee_754_and_operator_precedence(string expression, double expected)
    {
        EvaluateNumber(expression).Should().Be(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#exprlex", "3.7 Lexical Structure")]
    public void Operator_names_and_star_are_recognized_by_the_preceding_token()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "div", null);
        var root = document.DocumentElement!;
        foreach (var (name, value) in new[] { ("mod", "3"), ("and", "4"), ("div", "8") })
        {
            var child = document.CreateElementNS(null, name);
            child.AppendChild(document.CreateTextNode(value));
            root.AppendChild(child);
        }

        Evaluate("mod * and", root).NumberValue.Should().Be(12);
        Evaluate("div div and", root).NumberValue.Should().Be(2);
        Evaluate("div mod mod", root).NumberValue.Should().Be(2);
        Evaluate("count(*)", root).NumberValue.Should().Be(3);
        Evaluate("count(/div/*)", root).NumberValue.Should().Be(3);
        Evaluate("count(child :: and)", root).NumberValue.Should().Be(1);
        Evaluate("and and and", root).BooleanValue.Should().BeTrue();
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-string", "4.2 String Functions")]
    [DataRow("string(1 div 0)", "Infinity")]
    [DataRow("string(-1 div 0)", "-Infinity")]
    [DataRow("string(0 div 0)", "NaN")]
    [DataRow("string(-0)", "0")]
    [DataRow("string(0 * -1)", "0")]
    [DataRow("string(100)", "100")]
    [DataRow("string(-12)", "-12")]
    [DataRow("string(1.5)", "1.5")]
    [DataRow("string(-0.5)", "-0.5")]
    [DataRow("string(0.1 + 0.2)", "0.30000000000000004")]
    [DataRow("string(1000000000000000000000)", "1000000000000000000000")]
    [DataRow("string(0.0000001)", "0.0000001")]
    [DataRow("string(1 div 3)", "0.3333333333333333")]
    [DataRow("string(true())", "true")]
    [DataRow("string(false())", "false")]
    [DataRow("string('')", "")]
    public void String_conversion_formats_numbers_without_exponents(string expression, string expected)
    {
        EvaluateString(expression).Should().Be(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-number", "4.4 Number Functions")]
    [DataRow("number('  12.5 ')", 12.5d)]
    [DataRow("number('-.5')", -0.5d)]
    [DataRow("number('7.')", 7d)]
    [DataRow("number(true())", 1d)]
    [DataRow("number(false())", 0d)]
    [DataRow("floor(-1.5)", -2d)]
    [DataRow("ceiling(1.2)", 2d)]
    [DataRow("round(2.5)", 3d)]
    [DataRow("round(-2.5)", -2d)]
    [DataRow("round(1.4999)", 1d)]
    [DataRow("round(0.49999999999999994)", 0d)]
    [DataRow("round(-1.6)", -2d)]
    [DataRow("sum(//nothing)", 0d)]
    public void Number_functions_follow_the_recommendation(string expression, double expected)
    {
        EvaluateNumber(expression).Should().Be(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-number", "4.4 Number Functions")]
    [DataRow("number('+1')")]
    [DataRow("number('1e3')")]
    [DataRow("number('Infinity')")]
    [DataRow("number('')")]
    [DataRow("number('-')")]
    [DataRow("number('1 2')")]
    [DataRow("number('0x10')")]
    [DataRow("round(0 div 0)")]
    public void Number_conversion_of_non_numbers_is_nan(string expression)
    {
        EvaluateNumber(expression).Should().Be(double.NaN);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-round", "4.4 round()")]
    public void Round_keeps_infinities_and_gives_negative_zero_between_minus_half_and_zero()
    {
        EvaluateNumber("round(1 div 0)").Should().Be(double.PositiveInfinity);
        EvaluateNumber("round(-1 div 0)").Should().Be(double.NegativeInfinity);
        EvaluateNumber("1 div round(-0.4)").Should().Be(double.NegativeInfinity);
        EvaluateNumber("1 div round(-0.5)").Should().Be(double.NegativeInfinity);
        EvaluateNumber("1 div round(-0)").Should().Be(double.NegativeInfinity);
        EvaluateNumber("1 div ceiling(-0.5)").Should().Be(double.NegativeInfinity);
        EvaluateNumber("1 div round(0.4)").Should().Be(double.PositiveInfinity);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-sum", "4.4 sum()")]
    public void Sum_adds_the_numeric_string_values_of_a_node_set()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", null);
        var root = document.DocumentElement!;
        root.SetAttribute("a", "1.5");
        root.SetAttribute("b", " 2 ");

        Evaluate("sum(@*)", root).NumberValue.Should().Be(3.5);
        Evaluate("sum(@* | .)", root).NumberValue.Should().Be(double.NaN);
    }

    // ---- §4.2 string functions -----------------------------------------------------------

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#section-String-Functions", "4.2 String Functions")]
    [DataRow("concat('a', 'b', 'c', 1)", "abc1")]
    [DataRow("substring-before('1999/04/01', '/')", "1999")]
    [DataRow("substring-before('1999/04/01', 'x')", "")]
    [DataRow("substring-after('1999/04/01', '/')", "04/01")]
    [DataRow("substring-after('1999/04/01', '19')", "99/04/01")]
    [DataRow("substring-after('abc', '')", "abc")]
    [DataRow("substring('12345', 2, 3)", "234")]
    [DataRow("substring('12345', 2)", "2345")]
    [DataRow("substring('12345', 1.5, 2.6)", "234")]
    [DataRow("substring('12345', 0, 3)", "12")]
    [DataRow("substring('12345', 0 div 0, 3)", "")]
    [DataRow("substring('12345', 1, 0 div 0)", "")]
    [DataRow("substring('12345', -42, 1 div 0)", "12345")]
    [DataRow("substring('12345', -1 div 0, 1 div 0)", "")]
    [DataRow("substring('\U0001D11Eab', 2)", "ab")]
    [DataRow("normalize-space('  a  b \n\t c ')", "a b c")]
    [DataRow("translate('bar', 'abc', 'ABC')", "BAr")]
    [DataRow("translate('--aaa--', 'abc-', 'ABC')", "AAA")]
    [DataRow("translate('aba', 'aa', 'xy')", "xbx")]
    public void String_functions_return_the_recommendation_results(string expression, string expected)
    {
        EvaluateString(expression).Should().Be(expected);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#section-String-Functions", "4.2 String Functions")]
    public void String_predicates_and_lengths_count_characters()
    {
        EvaluateBoolean("starts-with('abc', 'ab')").Should().BeTrue();
        EvaluateBoolean("starts-with('abc', 'bc')").Should().BeFalse();
        EvaluateBoolean("contains('abc', 'b')").Should().BeTrue();
        EvaluateBoolean("contains('abc', '')").Should().BeTrue();
        EvaluateNumber("string-length('abc')").Should().Be(3);
        EvaluateNumber("string-length('\U0001D11E')").Should().Be(1);
        EvaluateNumber("string-length('')").Should().Be(0);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#section-String-Functions", "4.2 String Functions")]
    public void String_functions_without_arguments_use_the_context_node()
    {
        var doc = new ChapterDocument();

        Evaluate("string()", doc["s1"]).StringValue.Should().Be("S1deep");
        Evaluate("string-length()", doc["t3"]).NumberValue.Should().Be(12);
        Evaluate("normalize-space()", doc["p1"]).StringValue.Should().Be("w1");
        Evaluate("number()", doc["s1"]).NumberValue.Should().Be(double.NaN);
        Evaluate("string(//chapter)", doc.Document).StringValue.Should().Be("Chapter Onew1plainw2w3w4w5S1deepdeeper");
        Evaluate("string(@id)", doc["c2"]).StringValue.Should().Be("c2");
    }

    // ---- §4.1 node-set and §4.3 boolean functions ----------------------------------------

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#section-Node-Set-Functions", "4.1 Node Set Functions")]
    public void Node_set_functions_count_and_name_nodes()
    {
        var doc = new ChapterDocument();

        Evaluate("count(//para)", doc.Document).NumberValue.Should().Be(11);
        Evaluate("count(//chapter[last()]/preceding-sibling::*)", doc.Document).NumberValue.Should().Be(4);
        Evaluate("name(//*[@lang][1])", doc.Document).StringValue.Should().Be("section");
        Evaluate("local-name(//nothing)", doc.Document).StringValue.Should().Be("");
        Evaluate("name(@*[2])", doc["e1"]).StringValue.Should().Be("assistant");
        doc.Select("//para[position() = last()]").Should().Equal("p6", "p7", "p8", "p9", "p10", "p11");
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-id", "4.1 id()")]
    public void Id_selects_elements_by_whitespace_separated_ids_in_document_order()
    {
        var doc = new ChapterDocument();

        doc.Select("id('c4 c2')").Should().Equal("c2", "c4");
        doc.Select("id('  c3\n')").Should().Equal("c3");
        doc.Select("id('nope')").Should().BeEmpty();
        doc.Select("id(//chapter[1]/@id)/title").Should().Equal("t1");
        doc.Select("id('c1')/para[2]").Should().Equal("p2");
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-id", "4.1 id()")]
    public void Id_with_a_node_set_argument_uses_each_node_string_value()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", null);
        var root = document.DocumentElement!;
        var refs = document.CreateElementNS(null, "refs");
        refs.AppendChild(document.CreateTextNode("b a"));
        root.AppendChild(refs);
        foreach (var id in new[] { "a", "b", "a" })
        {
            var target = document.CreateElementNS(null, "t");
            target.SetAttribute("id", id);
            root.AppendChild(target);
        }

        var result = Evaluate("id(refs)", root, XPathResult.OrderedNodeSnapshotType);

        result.SnapshotLength.Should().Be(2);
        result.SnapshotItem(0).Should().BeSameAs(root.ChildNodes.ElementAt(1));
        result.SnapshotItem(1).Should().BeSameAs(root.ChildNodes.ElementAt(2));
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-id", "4.1 id()")]
    public void Id_finds_the_root_element_of_a_detached_tree()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "", null);
        var top = document.CreateElementNS(null, "top");
        top.SetAttribute("id", "t");
        var child = document.CreateElementNS(null, "child");
        top.AppendChild(child);

        Evaluate("id('t')", child, XPathResult.FirstOrderedNodeType).SingleNodeValue.Should().BeSameAs(top);
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#function-lang", "4.3 lang()")]
    public void Lang_matches_the_nearest_xml_lang_ignoring_case_and_subtags()
    {
        var document = new DomImplementation(new Document()).CreateDocument(null, "r", null);
        var root = document.DocumentElement!;
        root.SetAttributeNS(XmlNamespace, "xml:lang", "en-US");
        var inner = document.CreateElementNS(null, "inner");
        inner.SetAttributeNS(XmlNamespace, "xml:lang", "de");
        root.AppendChild(inner);
        var plain = document.CreateElementNS(null, "plain");
        plain.SetAttribute("lang", "fr");
        root.AppendChild(plain);

        EvaluateBoolean("lang('en')", root).Should().BeTrue();
        EvaluateBoolean("lang('EN-us')", root).Should().BeTrue();
        EvaluateBoolean("lang('e')", root).Should().BeFalse();
        EvaluateBoolean("lang('en')", inner).Should().BeFalse();
        EvaluateBoolean("lang('de')", inner).Should().BeTrue();
        EvaluateBoolean("lang('en')", plain).Should().BeTrue();
        EvaluateBoolean("lang('fr')", plain).Should().BeFalse();
        EvaluateBoolean("lang('en')", document).Should().BeFalse();
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#section-Boolean-Functions", "4.3 Boolean Functions")]
    [DataRow("boolean(0)", false)]
    [DataRow("boolean(-0)", false)]
    [DataRow("boolean(0 div 0)", false)]
    [DataRow("boolean(0.5)", true)]
    [DataRow("boolean('0')", true)]
    [DataRow("boolean('')", false)]
    [DataRow("boolean(//nothing)", false)]
    [DataRow("not(true())", false)]
    [DataRow("not('')", true)]
    public void Boolean_function_converts_each_type(string expression, bool expected)
    {
        EvaluateBoolean(expression).Should().Be(expected);
    }

    // ---- Errors --------------------------------------------------------------------------

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathEvaluator-createExpression", "createExpression")]
    [DataRow("")]
    [DataRow("//")]
    [DataRow("/ /")]
    [DataRow("foo(")]
    [DataRow("1 +")]
    [DataRow("para[")]
    [DataRow("unknown()")]
    [DataRow("count()")]
    [DataRow("count(1, 2)")]
    [DataRow("concat('a')")]
    [DataRow("$x")]
    [DataRow("@")]
    [DataRow("bogus::para")]
    [DataRow("child:: :para")]
    [DataRow("'unterminated")]
    [DataRow("1 ! 2")]
    [DataRow("para foo")]
    [DataRow("processing-instruction(1)")]
    public void Invalid_expressions_throw_syntax_error(string expression)
    {
        var act = () => XPathExpression.Compile(expression, null);

        act.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathEvaluator-createExpression", "createExpression")]
    public void Unresolved_prefixes_throw_namespace_error()
    {
        var withoutResolver = () => XPathExpression.Compile("//x:item", null);
        var unknownPrefix = () => XPathExpression.Compile("//x:item", static _ => null);
        var wildcard = () => XPathExpression.Compile("//x:*", static _ => null);

        withoutResolver.Should().Throw<DomException>().Which.Name.Should().Be("NamespaceError");
        unknownPrefix.Should().Throw<DomException>().Which.Name.Should().Be("NamespaceError");
        wildcard.Should().Throw<DomException>().Which.Name.Should().Be("NamespaceError");
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathEvaluator-createExpression", "createExpression")]
    public void Resolver_is_asked_once_for_each_prefix()
    {
        var asked = new List<string>();

        XPathExpression.Compile("//a:x | //a:y | //b:z", prefix =>
        {
            asked.Add(prefix);
            return "urn:" + prefix;
        });

        asked.Should().Equal("a", "b");
    }

    [SpecFact]
    [Spec("xpath", "https://www.w3.org/TR/xpath-10/#node-sets", "3.3 Node-sets")]
    public void Node_set_operations_on_other_types_throw_type_errors()
    {
        var context = new ChapterDocument().Document;

        var union = () => Evaluate("1 | //para", context);
        var count = () => Evaluate("count('a')", context);
        var path = () => Evaluate("string('a')/b", context);
        var filter = () => Evaluate("(1)[1]", context);

        union.Should().Throw<XPathTypeException>();
        count.Should().Throw<XPathTypeException>();
        path.Should().Throw<XPathTypeException>();
        filter.Should().Throw<XPathTypeException>();
    }

    // ---- XPathResult ---------------------------------------------------------------------

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResultType", "XPathResultType")]
    public void Any_type_keeps_the_natural_type_and_iterates_node_sets()
    {
        var doc = new ChapterDocument();

        Evaluate("1 + 1", doc.Document).ResultType.Should().Be(XPathResult.NumberType);
        Evaluate("'a'", doc.Document).ResultType.Should().Be(XPathResult.StringType);
        Evaluate("1 = 1", doc.Document).ResultType.Should().Be(XPathResult.BooleanType);
        Evaluate("//para", doc.Document).ResultType.Should().Be(XPathResult.UnorderedNodeIteratorType);
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathEvaluator-evaluate", "evaluate")]
    public void Requested_primitive_types_convert_with_xpath_functions()
    {
        var doc = new ChapterDocument();

        Evaluate("//chapter[2]/olist", doc.Document, XPathResult.StringType).StringValue.Should().Be("onetwo");
        Evaluate("//para", doc.Document, XPathResult.BooleanType).BooleanValue.Should().BeTrue();
        Evaluate("'12'", doc.Document, XPathResult.NumberType).NumberValue.Should().Be(12);
        Evaluate("12", doc.Document, XPathResult.StringType).StringValue.Should().Be("12");
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathEvaluator-evaluate", "evaluate")]
    public void Node_result_types_require_a_node_set_and_known_types()
    {
        var context = new ChapterDocument().Document;

        var number = () => Evaluate("1", context, XPathResult.OrderedNodeSnapshotType);
        var unknown = () => Evaluate("//para", context, 10);

        number.Should().Throw<XPathTypeException>();
        unknown.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathEvaluator-evaluate", "evaluate")]
    public void Document_types_and_fragments_are_not_valid_context_nodes()
    {
        var document = new Document();
        var expression = XPathExpression.Compile(".", null);

        var fragment = () => expression.Evaluate(document.CreateDocumentFragment(), XPathResult.AnyType, null);
        var doctype = () => expression.Evaluate(document.CreateDocumentType("html"), XPathResult.AnyType, null);

        fragment.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
        doctype.Should().Throw<DomException>().Which.Name.Should().Be("NotSupportedError");
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult", "XPathResult")]
    public void Accessors_of_another_result_type_throw_type_errors()
    {
        var doc = new ChapterDocument();
        var number = Evaluate("1", doc.Document);
        var iterator = Evaluate("//para", doc.Document, XPathResult.OrderedNodeIteratorType);

        number.Invoking(r => r.StringValue).Should().Throw<XPathTypeException>();
        number.Invoking(r => r.BooleanValue).Should().Throw<XPathTypeException>();
        number.Invoking(r => r.SingleNodeValue).Should().Throw<XPathTypeException>();
        number.Invoking(r => r.SnapshotLength).Should().Throw<XPathTypeException>();
        number.Invoking(r => r.IterateNext()).Should().Throw<XPathTypeException>();
        number.Invoking(r => r.SnapshotItem(0)).Should().Throw<XPathTypeException>();
        iterator.Invoking(r => r.NumberValue).Should().Throw<XPathTypeException>();
        number.InvalidIteratorState.Should().BeFalse();
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult", "XPathResult")]
    public void Single_node_results_give_the_first_node_in_document_order_or_null()
    {
        var doc = new ChapterDocument();

        Evaluate("//para | //title", doc.Document, XPathResult.FirstOrderedNodeType).SingleNodeValue.Should().BeSameAs(doc["t1"]);
        Evaluate("//para", doc.Document, XPathResult.AnyUnorderedNodeType).SingleNodeValue.Should().BeSameAs(doc["p1"]);
        Evaluate("//nothing", doc.Document, XPathResult.FirstOrderedNodeType).SingleNodeValue.Should().BeNull();
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult-iterateNext", "iterateNext")]
    public void Iterators_walk_in_document_order_and_fail_after_a_mutation()
    {
        var doc = new ChapterDocument();
        var result = Evaluate("//item", doc.Document, XPathResult.UnorderedNodeIteratorType);

        var first = result.IterateNext();
        result.InvalidIteratorState.Should().BeFalse();
        doc["o1"].AppendChild(doc.Document.CreateElementNS(null, "item"));

        first.Should().BeSameAs(doc["i1"]);
        result.InvalidIteratorState.Should().BeTrue();
        result.Invoking(r => r.IterateNext()).Should().Throw<DomException>().Which.Name.Should().Be("InvalidStateError");
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult-iterateNext", "iterateNext")]
    public void Attribute_and_text_changes_also_invalidate_iterators()
    {
        var doc = new ChapterDocument();
        var byAttribute = Evaluate("//item", doc.Document, XPathResult.OrderedNodeIteratorType);
        ((Element)doc["i1"]).SetAttribute("n", "1");
        var byText = Evaluate("//item", doc.Document, XPathResult.OrderedNodeIteratorType);
        ((Text)doc["i2"].FirstChild!).Data = "changed";

        byAttribute.InvalidIteratorState.Should().BeTrue();
        byText.InvalidIteratorState.Should().BeTrue();
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult-iterateNext", "iterateNext")]
    public void Iterator_returns_null_after_the_last_node()
    {
        var doc = new ChapterDocument();
        var result = Evaluate("//item", doc.Document, XPathResult.OrderedNodeIteratorType);

        result.IterateNext().Should().BeSameAs(doc["i1"]);
        result.IterateNext().Should().BeSameAs(doc["i2"]);
        result.IterateNext().Should().BeNull();
        result.IterateNext().Should().BeNull();
    }

    [SpecFact]
    [Spec("dom-xpath", "https://www.w3.org/TR/DOM-Level-3-XPath/xpath.html#XPathResult-snapshotItem", "snapshotItem")]
    public void Snapshots_survive_mutation_and_return_null_out_of_range()
    {
        var doc = new ChapterDocument();
        var result = Evaluate("//item", doc.Document, XPathResult.UnorderedNodeSnapshotType);

        doc["o1"].RemoveChild(doc["i1"]);

        result.SnapshotLength.Should().Be(2);
        result.SnapshotItem(0).Should().BeSameAs(doc["i1"]);
        result.SnapshotItem(2).Should().BeNull();
        result.SnapshotItem(-1).Should().BeNull();
        result.InvalidIteratorState.Should().BeFalse();
    }
}
