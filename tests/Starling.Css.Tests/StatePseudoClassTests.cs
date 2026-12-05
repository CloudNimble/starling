// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Css.Tests;

/// <summary>The <c>:state()</c> pseudo-class of CSS Custom State.</summary>
[TestClass]
[Spec("css-custom-state", "https://html.spec.whatwg.org/multipage/semantics-other.html#selector-custom", "4.16.3")]
public sealed class StatePseudoClassTests
{
    [SpecFact]
    public void State_takes_one_identifier_with_pseudo_class_specificity()
    {
        var selector = SelectorParser.ParseDomSelectorList("x-a:state(checked)").Selectors.Single();

        selector.Specificity.Should().Be(new Specificity(0, 1, 1));
        SelectorSerializer.Serialize(SelectorParser.ParseDomSelectorList(":state(checked)")).Should().Be(":state(checked)");
    }

    [SpecFact]
    [DataRow(":state()")]
    [DataRow(":state(a b)")]
    [DataRow(":state(1)")]
    [DataRow(":state(\"a\")")]
    [DataRow(":state(--a, b)")]
    public void State_rejects_anything_but_one_identifier(string source)
    {
        var parse = () => SelectorParser.ParseDomSelectorList(source);

        parse.Should().Throw<FormatException>();
    }

    [SpecFact]
    public void State_does_not_match_an_element_without_custom_states()
    {
        var doc = new Document();
        var element = doc.CreateElement("x-a");
        doc.AppendChild(element);

        SelectorMatcher.Matches(SelectorParser.ParseDomSelectorList(":state(on)"), element).Should().BeFalse();
        SelectorMatcher.Matches(SelectorParser.ParseDomSelectorList(":not(:state(on))"), element).Should().BeTrue();
    }
}
