using AwesomeAssertions;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Css.Tests;

[Spec("selectors-4", "https://www.w3.org/TR/selectors-4/")]

[TestClass]
public sealed class SelectorParserTests
{
    [TestMethod]
    public void Parses_compound_selector_with_id_class_attribute_and_pseudo()
    {
        var selector = SelectorParser.ParseSelectorList("article#main.card[data-kind='promo']:first-child")
            .Selectors.Should().ContainSingle().Subject;

        selector.Parts.Should().ContainSingle();
        var simpleSelectors = selector.RightmostCompound.SimpleSelectors;
        simpleSelectors[0].Should().BeOfType<TypeSelector>().Which.LocalName.Should().Be("article");
        simpleSelectors[1].Should().BeOfType<IdSelector>().Which.Id.Should().Be("main");
        simpleSelectors[2].Should().BeOfType<ClassSelector>().Which.ClassName.Should().Be("card");
        simpleSelectors[3].Should().BeOfType<AttributeSelector>().Which.Should().Match<AttributeSelector>(
            attr => attr.Name == "data-kind" &&
                    attr.Operator == AttributeOperator.Equals &&
                    attr.Value == "promo");
        simpleSelectors[4].Should().BeOfType<PseudoClassSelector>().Which.Name.Should().Be("first-child");
        selector.Specificity.Should().Be(new Specificity(1, 3, 1));
    }

    [TestMethod]
    public void Preserves_descendant_and_explicit_combinators()
    {
        var selector = SelectorParser.ParseSelectorList("main > article.card p + a")
            .Selectors.Should().ContainSingle().Subject;

        selector.Parts.Select(p => p.CombinatorFromPrevious).Should().ContainInOrder(
            SelectorCombinator.None,
            SelectorCombinator.Child,
            SelectorCombinator.Descendant,
            SelectorCombinator.NextSibling);
    }

    [TestMethod]
    public void Where_has_zero_specificity_and_is_uses_argument_specificity()
    {
        var where = SelectorParser.ParseSelectorList(":where(#hero)").Selectors.Single();
        var isSelector = SelectorParser.ParseSelectorList(":is(#hero, .card)").Selectors.Single();

        where.Specificity.Should().Be(Specificity.Zero);
        isSelector.Specificity.Should().Be(new Specificity(1, 0, 0));
    }

    [TestMethod]
    public void Pseudo_class_is_allowed_after_pseudo_element()
    {
        // ::-webkit-scrollbar-thumb:window-inactive — real selector encountered on mcmaster.com.
        var selector = SelectorParser.ParseSelectorList("::-webkit-scrollbar-thumb:window-inactive")
            .Selectors.Should().ContainSingle().Subject;

        var simples = selector.RightmostCompound.SimpleSelectors;
        simples.Should().HaveCount(2);
        simples[0].Should().BeOfType<PseudoElementSelector>()
            .Which.Name.Should().Be("-webkit-scrollbar-thumb");
        simples[1].Should().BeOfType<PseudoClassSelector>()
            .Which.Name.Should().Be("window-inactive");
    }

    [TestMethod]
    public void Pseudo_element_target_is_recognized_with_trailing_pseudo_class()
    {
        // ::before:hover must still be treated as a pseudo-element-targeting rule for the cascade,
        // not as a constraint on the element itself.
        var selector = SelectorParser.ParseSelectorList("a::before:hover").Selectors.Single();
        selector.TargetPseudoElement.Should().Be(PseudoElement.Before);
    }

    [TestMethod]
    public void Class_after_pseudo_element_is_rejected()
    {
        Action act = () => SelectorParser.ParseSelectorList("::before.foo");
        act.Should().Throw<FormatException>();
    }
    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#scope-match-a-selectors-string")]
    [DataRow("")]
    [DataRow("[")]
    [DataRow("]")]
    [DataRow("(")]
    [DataRow(")")]
    [DataRow("{")]
    [DataRow("}")]
    [DataRow("<")]
    [DataRow(">")]
    [DataRow("#")]
    [DataRow("#5cm")]
    [DataRow("div,")]
    [DataRow(",div")]
    [DataRow("div,,p")]
    [DataRow(".")]
    [DataRow(".5cm")]
    [DataRow("..test")]
    [DataRow(".foo..quux")]
    [DataRow(".bar.")]
    [DataRow("div % address, p")]
    [DataRow("div ++ address, p")]
    [DataRow("div ~~ address, p")]
    [DataRow("div >")]
    [DataRow("[*=test]")]
    [DataRow("[*|*=test]")]
    [DataRow("[class= space unquoted ]")]
    [DataRow("[class=a b]")]
    [DataRow("div:example")]
    [DataRow(":example")]
    [DataRow("div:linkexample")]
    [DataRow("div::example")]
    [DataRow("::example")]
    [DataRow(":::before")]
    [DataRow(":: before")]
    [DataRow("ns|div")]
    [DataRow(":not(ns|div)")]
    [DataRow(":not(div,)")]
    [DataRow("[ns|title]")]
    [DataRow("^|div")]
    [DataRow("$|div")]
    [DataRow(">*")]
    [DataRow("div:nth-child(foo)")]
    public void Dom_query_rejects_an_invalid_selector_with_a_SyntaxError(string selector)
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        doc.AppendChild(div);

        var matches = () => div.Matches(selector);
        var query = () => doc.QuerySelectorAll(selector).ToList();

        matches.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
        query.Should().Throw<DomException>().Which.Name.Should().Be("SyntaxError");
    }

    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#scope-match-a-selectors-string")]
    [DataRow("div", true)]
    [DataRow("DIV, p", true)]
    [DataRow("*|div", true)]
    [DataRow("*|*", true)]
    [DataRow("[*|title]", true)]
    [DataRow("[|title]", true)]
    [DataRow("[title|=\"x\"]", false)]
    [DataRow("div:not(p)", true)]
    [DataRow(":is(div, :example)", true)]
    [DataRow(":where(:example)", false)]
    [DataRow("div:first-child:hover", false)]
    [DataRow("div::before", false)]
    [DataRow("div:before", false)]
    [DataRow(":nth-child(2n + 1)", true)]
    [DataRow(":nth-child(odd of div)", true)]
    [DataRow("div > *", false)]
    [DataRow(":root", true)]
    [DataRow(":not(:empty)", false)]
    public void Dom_query_accepts_a_valid_selector(string selector, bool matchesDiv)
    {
        var doc = new Document();
        var div = doc.CreateElement("div");
        div.SetAttribute("title", "t");
        doc.AppendChild(div);

        div.Matches(selector).Should().Be(matchesDiv);
    }
}
