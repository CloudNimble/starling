using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Spec;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Tests;

[Spec("css-pseudo-4", "https://www.w3.org/TR/css-pseudo-4/")]

[TestClass]
public sealed class PseudoElementTests
{
    [TestMethod]
    public void Double_colon_before_parses_and_carries_kind()
    {
        var selector = SelectorParser.ParseSelectorList("p::before").Selectors.Single();
        var simples = selector.RightmostCompound.SimpleSelectors;
        simples.Should().HaveCount(2);
        simples[1].Should().BeOfType<PseudoElementSelector>().Which.Kind.Should().Be(PseudoElement.Before);
        selector.TargetPseudoElement.Should().Be(PseudoElement.Before);
    }

    [TestMethod]
    public void Legacy_single_colon_pseudo_elements_become_pseudo_element()
    {
        var selector = SelectorParser.ParseSelectorList("p:before").Selectors.Single();
        var simples = selector.RightmostCompound.SimpleSelectors;
        simples[1].Should().BeOfType<PseudoElementSelector>().Which.Kind.Should().Be(PseudoElement.Before);
    }

    [TestMethod]
    public void Pseudo_element_matches_on_element_with_pseudo_filter()
    {
        var doc = new Document();
        var p = doc.CreateElement("p");
        doc.AppendChild(p);

        var selector = SelectorParser.ParseSelectorList("p::before").Selectors.Single();
        // Default context (no pseudo): rule with pseudo-element target should NOT match.
        SelectorMatcher.MatchWithResult(selector, p).Matched.Should().BeFalse();
        // With pseudo context: it should match and bubble up Before.
        var result = SelectorMatcher.MatchWithResult(selector, p,
            new SelectorMatchContext { PseudoElement = PseudoElement.Before });
        result.Matched.Should().BeTrue();
        result.Pseudo.Should().Be(PseudoElement.Before);
    }

    [TestMethod]
    public void Rule_without_pseudo_element_does_not_match_with_pseudo_context()
    {
        var doc = new Document();
        var p = doc.CreateElement("p");
        doc.AppendChild(p);

        var selector = SelectorParser.ParseSelectorList("p").Selectors.Single();
        SelectorMatcher.MatchWithResult(selector, p,
            new SelectorMatchContext { PseudoElement = PseudoElement.Before }).Matched.Should().BeFalse();
    }

    [TestMethod]
    public void Generated_pseudo_element_style_is_skipped_without_matching_content_declaration()
    {
        var doc = new Document();
        var p = doc.CreateElement("p");
        doc.AppendChild(p);

        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("p::before { color: red; }"));
        var elementStyle = engine.Compute(p);

        engine.ComputeGeneratedPseudoElement(p, PseudoElement.Before, elementStyle).Should().BeNull();

        engine.AddStyleSheet(CssParser.ParseStyleSheet("p::before { content: \"x\"; }"));
        engine.ComputeGeneratedPseudoElement(p, PseudoElement.Before, elementStyle).Should().NotBeNull();
    }

    [TestMethod]
    [Spec("css-style-attr", "https://www.w3.org/TR/css-style-attr/#interpret", section: "3")]
    public void Style_attribute_does_not_apply_to_pseudo_elements()
    {
        var doc = new Document();
        var p = doc.CreateElement("p");
        p.SetAttribute("style", "height: 50px; color: red");
        doc.AppendChild(p);

        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("p::before { content: \"\"; }"));
        var elementStyle = engine.Compute(p);
        var before = engine.ComputeGeneratedPseudoElement(p, PseudoElement.Before, elementStyle)!;

        // Chrome: height auto (not inherited), color red (inherited from p).
        before.GetPropertyValue("height").Should().Be("auto");
        before.GetPropertyValue("color").Should().Be(elementStyle.GetPropertyValue("color"));
    }

    [TestMethod]
    public void Pseudo_element_must_be_last_simple_selector()
    {
        // ::before.foo is illegal because .foo follows the pseudo-element.
        var act = () => SelectorParser.ParseSelectorList("p::before.foo");
        act.Should().Throw<FormatException>();
    }

    [SpecFact]
    [Spec("selectors-4", "https://www.w3.org/TR/selectors-4/#the-hover-pseudo", "9.1")]
    public void Pseudo_elements_use_the_host_interaction_context_unless_explicitly_overridden()
    {
        var doc = new Document();
        var p = doc.CreateElement("p");
        doc.AppendChild(p);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet("p:hover::before { content: 'hover'; width: 17px; }"));
        var style = engine.Compute(p);
        engine.ComputeGeneratedPseudoElement(p, PseudoElement.Before, style).Should().BeNull();
        engine.InteractionContext = new SelectorMatchContext { HoveredElement = p };
        engine.ComputeGeneratedPseudoElement(p, PseudoElement.Before, style).Should().NotBeNull();
        engine.ComputePseudoElement(p, PseudoElement.Before, style)!.GetPropertyValue("width").Should().Be("17px");
        engine.ComputeGeneratedPseudoElement(p, PseudoElement.Before, style, SelectorMatchContext.Default).Should().BeNull();
    }

    [TestMethod]
    [DataRow("::marker", PseudoElement.Marker)]
    [DataRow("::placeholder", PseudoElement.Placeholder)]
    [DataRow("::first-line", PseudoElement.FirstLine)]
    [DataRow("::first-letter", PseudoElement.FirstLetter)]
    [DataRow("::selection", PseudoElement.Selection)]
    [DataRow("::backdrop", PseudoElement.Backdrop)]
    [DataRow("::file-selector-button", PseudoElement.FileSelectorButton)]
    [DataRow("::details-content", PseudoElement.DetailsContent)]
    [DataRow("::cue", PseudoElement.Cue)]
    public void Recognized_pseudo_elements_have_expected_kind(string source, PseudoElement expected)
    {
        var selector = SelectorParser.ParseSelectorList($"div{source}").Selectors.Single();
        selector.TargetPseudoElement.Should().Be(expected);
    }

    // CSS Pseudo 4 §2: a pseudo-element rule applies when its originating element matches the selector, whatever
    // functional pseudo-classes or nesting the compounds use. Their arguments match elements, not pseudo-elements.
    [TestMethod]
    [DataRow(":is(.a, [b]) span::before")]
    [DataRow(":is([b]:not([c=\"x\"], [c=\"\"])) span::before")]
    [DataRow(":where(.a) > span::before")]
    [DataRow(":not(.z) span::before")]
    [DataRow(".a:is(div) span::before")]
    [DataRow(":is(div, section) > :is(span)::before")]
    [DataRow(".a { & span::before")]
    [DataRow("span { .a &::before")]
    [DataRow(":is(.a) { & > span::before")]
    [DataRow(":is(.a, [b]) span::after")]
    [DataRow(":where([b]) span::after")]
    [DataRow("span:not(.z)::after")]
    [DataRow("span:is(:first-child)::before")]
    [DataRow("div:has(> span) span::before")]
    [DataRow("span:nth-child(1 of :is(span))::before")]
    public void A_content_rule_after_a_functional_or_nested_ancestor_generates_its_pseudo_element(string selector)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var div = doc.CreateElement("div");
        div.SetAttribute("class", "a");
        div.SetAttribute("b", "");
        var span = doc.CreateElement("span");
        div.AppendChild(span);
        html.AppendChild(div);
        var pseudo = selector.EndsWith("::after", StringComparison.Ordinal) ? PseudoElement.After : PseudoElement.Before;
        var sheet = selector.Contains('{', StringComparison.Ordinal)
            ? selector + " { content: 'x'; width: 7px } }"
            : selector + " { content: 'x'; width: 7px }";

        foreach (var origin in new[] { StyleOrigin.Author, StyleOrigin.UserAgent })
        {
            var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
            engine.AddStyleSheet(CssParser.ParseStyleSheet(sheet, origin));

            var style = engine.Compute(span);
            engine.ComputeGeneratedPseudoElement(span, pseudo, style)?.GetPropertyValue("width")
                .Should().Be("7px", $"the {origin} rule generates the pseudo-element");
            engine.ComputePseudoElement(span, pseudo, style)!.GetPropertyValue("width").Should().Be("7px");
        }
    }

    [TestMethod]
    [DataRow("div:not(.a) span::before")]
    [DataRow("span:not(span)::before")]
    [DataRow(":is(section) span::before")]
    [DataRow("div:has(> p) span::before")]
    public void A_content_rule_whose_functional_argument_fails_generates_nothing(string selector)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var div = doc.CreateElement("div");
        div.SetAttribute("class", "a");
        var span = doc.CreateElement("span");
        div.AppendChild(span);
        html.AppendChild(div);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(selector + " { content: 'x' }"));

        engine.ComputeGeneratedPseudoElement(span, PseudoElement.Before, engine.Compute(span)).Should().BeNull();
    }

    [TestMethod]
    [DataRow("::marker", PseudoElement.Marker)]
    [DataRow("::placeholder", PseudoElement.Placeholder)]
    [DataRow("::selection", PseudoElement.Selection)]
    [DataRow("::first-line", PseudoElement.FirstLine)]
    [DataRow("::first-letter", PseudoElement.FirstLetter)]
    public void A_pseudo_element_rule_after_a_functional_ancestor_styles_its_pseudo_element(string pseudoSource, PseudoElement pseudo)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        var div = doc.CreateElement("div");
        div.SetAttribute("class", "a");
        var span = doc.CreateElement("span");
        div.AppendChild(span);
        html.AppendChild(div);
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            $":is(.a) span{pseudoSource} {{ color: rgb(1, 2, 3) }} :not(.a) > span{pseudoSource} {{ color: rgb(9, 9, 9) }}"));

        engine.ComputePseudoElement(span, pseudo, engine.Compute(span))!.GetPropertyValue("color").Should().Be("rgb(1, 2, 3)");
    }
}
