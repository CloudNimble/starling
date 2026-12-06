// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.Compat;

/// <summary>The engine knows the legacy <c>-webkit-</c> property names that
/// the Compatibility Standard lists and no others.</summary>
[TestClass]
public sealed class LegacyWebkitAliasTests
{
    [Spec("compat", "https://compat.spec.whatwg.org/#css-simple-aliases", section: "3.4.1")]
    [SpecFact]
    [DataRow("-webkit-transform", "rotate(10deg)", "transform")]
    [DataRow("-webkit-transition", "opacity 2s", "transition-duration")]
    [DataRow("-webkit-animation", "spin 3s", "animation-duration")]
    [DataRow("-webkit-border-radius", "4px", "border-top-left-radius")]
    [DataRow("-webkit-flex", "2", "flex-grow")]
    [DataRow("-webkit-flex-flow", "column wrap", "flex-wrap")]
    [DataRow("-webkit-box-shadow", "1px 1px red", "box-shadow")]
    [DataRow("-webkit-mask-image", "url(a.png)", "mask-image")]
    [DataRow("-webkit-line-clamp", "2", "line-clamp")]
    public void A_listed_alias_sets_the_property_it_names(string alias, string value, string property)
    {
        var aliased = Computed($"{alias}: {value}", property);

        SupportsEvaluator.Supports(alias, value).Should().BeTrue();
        aliased.Should().Be(Computed($"{alias["-webkit-".Length..]}: {value}", property));
        aliased.Should().NotBe(Computed(string.Empty, property));
    }

    [Spec("compat", "https://compat.spec.whatwg.org/#css-simple-aliases", section: "3.4.1")]
    [SpecFact]
    [DataRow("-webkit-color", "red", "color")]
    [DataRow("-webkit-margin-left", "5px", "margin-left")]
    [DataRow("-webkit-mask-mode", "luminance", "mask-mode")]
    [DataRow("-webkit-box-decoration-break", "clone", "box-decoration-break")]
    [DataRow("-webkit-opacity", "0.5", "opacity")]
    public void A_prefixed_name_the_standard_does_not_list_is_dropped(string alias, string value, string property)
    {
        SupportsEvaluator.Supports(alias, value).Should().BeFalse();
        Computed($"{alias}: {value}", property).Should().Be(Computed(string.Empty, property));
    }

    private static string Computed(string declarations, string property)
    {
        var doc = new Document();
        var el = doc.CreateElement("p");
        doc.AppendChild(el);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet($"p {{ {declarations} }}"));
        return engine.Compute(el).GetPropertyValue(property);
    }
}
