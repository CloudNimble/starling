using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssPropertiesValues1;

/// <summary>
/// Engine-integration conformance for <c>@property</c> registration
/// (<see href="https://www.w3.org/TR/css-properties-values-api-1/">CSS Properties and Values API 1</see> §2):
/// the style engine collects registered custom properties from attached
/// stylesheets and exposes their parsed descriptors.
/// </summary>
[TestClass]
[Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/", section: "2")]
public sealed class RegisteredPropertyEngineTests
{
    private static StyleEngine EngineWith(string css)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return engine;
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#registering-custom-properties", section: "2")]
    [SpecFact]
    public void Engine_collects_registered_property_from_attached_sheet()
    {
        var engine = EngineWith("@property --gap { syntax: \"<length>\"; inherits: true; initial-value: 8px; }");
        engine.RegisteredProperties.Should().ContainKey("--gap");
        var p = engine.RegisteredProperties["--gap"];
        p.Syntax.Should().Be("<length>");
        p.Inherits.Should().BeTrue();
        p.InitialValue.Should().Be("8px");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#registering-custom-properties", section: "2")]
    [SpecFact]
    public void Later_registration_of_same_name_wins()
    {
        var engine = EngineWith(
            "@property --c { syntax: \"<color>\"; inherits: false; initial-value: red; }" +
            "@property --c { syntax: \"<color>\"; inherits: false; initial-value: blue; }");
        engine.RegisteredProperties["--c"].InitialValue.Should().Be("blue");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#registering-custom-properties", section: "2")]
    [SpecFact]
    public void Registrations_follow_sheets_added_and_removed_after_a_read()
    {
        var engine = EngineWith("@property --c { syntax: \"<color>\"; inherits: false; initial-value: red; }");
        engine.RegisteredProperties["--c"].InitialValue.Should().Be("red");
        engine.CounterStyles.Render("later", 2).Should().NotContain("b2");

        var later = CssParser.ParseStyleSheet(
            "@property --c { syntax: \"<color>\"; inherits: false; initial-value: blue; }" +
            "@counter-style later { system: cyclic; symbols: a b2; }");
        engine.AddStyleSheet(later);
        engine.RegisteredProperties["--c"].InitialValue.Should().Be("blue");
        engine.CounterStyles.Render("later", 2).Should().Contain("b2");

        engine.RemoveStyleSheet(later);
        engine.RegisteredProperties["--c"].InitialValue.Should().Be("red");
        engine.CounterStyles.Render("later", 2).Should().NotContain("b2");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#registering-custom-properties", section: "2")]
    [SpecFact]
    public void Invalid_registration_is_not_collected()
    {
        // Missing initial-value for a non-universal syntax → invalid → dropped.
        var engine = EngineWith("@property --x { syntax: \"<length>\"; inherits: false; }");
        engine.RegisteredProperties.Should().NotContainKey("--x");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#initial-value-descriptor", section: "2.3")]
    [SpecFact]
    public void Registration_whose_initial_value_does_not_match_its_syntax_is_not_collected()
    {
        var engine = EngineWith("@property --x { syntax: \"<length>\"; inherits: false; initial-value: red; }");
        engine.RegisteredProperties.Should().NotContainKey("--x");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#initial-value-descriptor", section: "2.3")]
    [SpecFact]
    public void Initial_values_with_delimiters_and_urls_are_collected_and_applied()
    {
        const string Css =
            "@property --c { syntax: \"<color>\"; inherits: false; initial-value: rgb(0 0 255 / 50%); }"
            + "@property --u { syntax: \"<url>\"; inherits: false; initial-value: url(a.png); }"
            + "@property --s { syntax: \"*\"; inherits: false; initial-value: 1 / 2; }"
            + "div { color: var(--c); }";
        EngineWith(Css).RegisteredProperties.Keys.Should().BeEquivalentTo(["--c", "--u", "--s"]);
        EngineWith(Css).RegisteredProperties["--s"].InitialValue.Should().Be("1 / 2");
        var (_, child) = ComputePair(Css);
        child.GetColor(PropertyId.Color).Should().Match<Starling.Css.Values.CssColor>(c => c.R == 0 && c.G == 0 && c.B == 255 && c.AlphaF == 0.5);
        child.GetPropertyValue("--s").Should().Be("1 / 2");
    }

    private static (ComputedStyle Parent, ComputedStyle Child) ComputePair(string css)
    {
        var doc = new Document();
        var parent = doc.CreateElement("section");
        var child = doc.CreateElement("div");
        doc.AppendChild(parent);
        parent.AppendChild(child);
        var engine = EngineWith(css);
        return (engine.Compute(parent), engine.Compute(child));
    }

    private static CssLength Px(double value) => new(value, CssLengthUnit.Px);

    private const string LengthRegistrations =
        "@property --len { syntax: \"<length>\"; inherits: false; initial-value: 7px; }"
        + "@property --ilen { syntax: \"<length>\"; inherits: true; initial-value: 9px; }";

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#calculation-of-computed-values", section: "2.4")]
    [SpecFact]
    public void Value_of_the_wrong_type_is_invalid_at_computed_value_time()
    {
        // The non-inherited property takes its initial value, the inherited
        // one the parent's value.
        var (_, child) = ComputePair(LengthRegistrations
            + "section { --ilen: 5px; } div { --len: red; --ilen: red; margin-left: var(--len); margin-right: var(--ilen); }");
        child.Get(PropertyId.MarginLeft).Should().Be(Px(7));
        child.Get(PropertyId.MarginRight).Should().Be(Px(5));
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#calculation-of-computed-values", section: "2.4")]
    [SpecFact]
    public void Value_built_by_substitution_is_validated_against_the_syntax()
    {
        var (_, child) = ComputePair(LengthRegistrations
            + "div { --word: red; --size: 3px; --len: var(--word); --ilen: var(--size); margin-left: var(--len); margin-right: var(--ilen); }");
        child.Get(PropertyId.MarginLeft).Should().Be(Px(7));
        child.Get(PropertyId.MarginRight).Should().Be(Px(3));
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#inherits-descriptor", section: "2.2")]
    [SpecFact]
    public void Undeclared_property_takes_its_initial_value_and_inherits_only_when_registered_to()
    {
        var (parent, child) = ComputePair(LengthRegistrations
            + "section { --len: 1px; --ilen: 2px; margin-left: var(--len); } div { margin-left: var(--len); margin-right: var(--ilen); padding-left: var(--len); }");
        parent.Get(PropertyId.MarginLeft).Should().Be(Px(1));
        child.Get(PropertyId.MarginLeft).Should().Be(Px(7));
        child.Get(PropertyId.MarginRight).Should().Be(Px(2));
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#supported-names", section: "5")]
    [SpecFact]
    public void Syntax_alternatives_and_multipliers_accept_matching_values_only()
    {
        const string Registrations =
            "@property --a { syntax: \"<length> | auto\"; inherits: false; initial-value: 5px; }"
            + "@property --l { syntax: \"<length>+\"; inherits: false; initial-value: 0px 1px; }"
            + "@property --c { syntax: \"<color>#\"; inherits: false; initial-value: red; }";
        var (_, accepted) = ComputePair(Registrations
            + "div { --a: auto; --l: 1px 2px; --c: blue, rgb(1, 2, 3); width: var(--a); margin: var(--l); background-color: var(--c); }");
        accepted.Get(PropertyId.Width).Should().Be(new CssKeyword("auto"));
        accepted.Get(PropertyId.MarginTop).Should().Be(Px(1));
        accepted.Get(PropertyId.MarginRight).Should().Be(Px(2));

        var (_, rejected) = ComputePair(Registrations
            + "div { --a: none; --l: 1px, 2px; --c: blue 3px; width: var(--a); margin: var(--l); outline-color: var(--c); }");
        rejected.Get(PropertyId.Width).Should().Be(Px(5));
        rejected.Get(PropertyId.MarginTop).Should().Be(Px(0));
        rejected.Get(PropertyId.MarginRight).Should().Be(Px(1));
        rejected.GetColor(PropertyId.OutlineColor).Should().Be(new Starling.Css.Values.CssColor(255, 0, 0));
    }
}
