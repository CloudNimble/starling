using AwesomeAssertions;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Css.Tests;

[Spec("selectors-4", "https://www.w3.org/TR/selectors-4/")]

[TestClass]
public sealed class SelectorMatcherTests
{
    [TestMethod]
    public void Matches_right_to_left_across_combinators()
    {
        var doc = new Document();
        var main = doc.CreateElement("main");
        var article = doc.CreateElement("article");
        article.ClassList.Add("card");
        var p = doc.CreateElement("p");
        var a = doc.CreateElement("a");
        doc.AppendChild(main);
        main.AppendChild(article);
        article.AppendChild(p);
        article.AppendChild(a);

        var selector = SelectorParser.ParseSelectorList("main > article.card p + a");

        SelectorMatcher.Matches(selector, a).Should().BeTrue();
        SelectorMatcher.Matches(selector, p).Should().BeFalse();
    }

    [TestMethod]
    public void Matches_attribute_operators_and_structural_pseudos()
    {
        var doc = new Document();
        var root = doc.CreateElement("div");
        var first = doc.CreateElement("span");
        var second = doc.CreateElement("span");
        second.SetAttribute("data-tags", "alpha beta");
        doc.AppendChild(root);
        root.AppendChild(first);
        root.AppendChild(second);

        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("span:first-child"), first).Should().BeTrue();
        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("span:nth-child(2)[data-tags~=beta]"), second).Should().BeTrue();
        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("span:only-child"), second).Should().BeFalse();
    }

    [TestMethod]
    public void Matches_is_where_not_and_lang()
    {
        var doc = new Document();
        var root = doc.CreateElement("div");
        root.SetAttribute("lang", "en-US");
        var child = doc.CreateElement("p");
        child.ClassList.Add("intro");
        doc.AppendChild(root);
        root.AppendChild(child);

        SelectorMatcher.Matches(SelectorParser.ParseSelectorList(":is(p, a).intro:not(.hidden):lang(en)"), child)
            .Should().BeTrue();
    }
    [TestMethod]
    [Spec("selectors-4", "https://drafts.csswg.org/selectors-4/#attribute-substrings")]
    [DataRow("[class^=\"\"]")]
    [DataRow("[class$=\"\"]")]
    [DataRow("[class*=\"\"]")]
    public void Substring_attribute_selector_with_an_empty_value_matches_nothing(string selector)
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        div.SetAttribute("class", "");
        doc.AppendChild(div);

        SelectorMatcher.Matches(SelectorParser.ParseSelectorList(selector), div).Should().BeFalse();
    }

    [TestMethod]
    [Spec("selectors-4", "https://drafts.csswg.org/selectors-4/#attrnmsp")]
    public void Attribute_namespace_prefix_selects_by_attribute_namespace()
    {
        const string xlink = "http://www.w3.org/1999/xlink";
        var doc = new Document();
        var svg = doc.CreateElementNS("http://www.w3.org/2000/svg", "svg");
        var use = doc.CreateElementNS("http://www.w3.org/2000/svg", "use");
        use.SetAttributeNS(xlink, "xlink:href", "#a");
        doc.AppendChild(svg);
        svg.AppendChild(use);

        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("[*|href]"), use).Should().BeTrue();
        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("[|href]"), use).Should().BeFalse();
        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("[href]"), use).Should().BeFalse();
    }

    [TestMethod]
    [Spec("selectors-4", "https://drafts.csswg.org/selectors-4/#attribute-selectors")]
    public void Attribute_name_case_is_ignored_only_for_html_elements_in_an_html_document()
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        div.SetAttribute("title", "t");
        var svg = doc.CreateElementNS("http://www.w3.org/2000/svg", "svg");
        svg.SetAttributeNS(null, "viewBox", "0 0 1 1");
        doc.AppendChild(div);
        div.AppendChild(svg);

        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("[*|TiTlE]"), div).Should().BeTrue();
        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("[TITLE]"), div).Should().BeTrue();
        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("[viewBox]"), svg).Should().BeTrue();
        SelectorMatcher.Matches(SelectorParser.ParseSelectorList("[viewbox]"), svg).Should().BeFalse();
    }
}
