using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssVariables1;

/// <summary>
/// <see href="https://www.w3.org/TR/css-variables-1/#cycles">CSS Variables L1 §3.3</see>:
/// cycle detection in <c>var()</c> chains.
/// </summary>
[TestClass]
[Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/", section: "3.3")]
public sealed class VarCycleDetectionTests
{
    private static readonly Starling.Css.Values.CssColor s_red = new(255, 0, 0);
    private static readonly Starling.Css.Values.CssColor s_blue = new(0, 0, 255);

    // Builds parent > child, applies the author sheet, and computes the child.
    // The parent fixes `color: green` so an invalid-at-computed-value-time
    // `color` on the child resolves to the inherited value (green) — proving
    // the cyclic var() did NOT supply a value.
    private static ComputedStyle ComputeChild(string childCss)
    {
        var doc = new Document();
        var parent = doc.CreateElement("section");
        var child = doc.CreateElement("div");
        doc.AppendChild(parent);
        parent.AppendChild(child);

        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "section { color: green; } div { " + childCss + " }"));
        return engine.Compute(child);
    }

    [SpecFact]
    public void Direct_self_reference_makes_property_invalid()
    {
        // --a: var(--a);   →   --a computes to the guaranteed-invalid value;
        //                       any property using var(--a) falls back / uses unset.
        var style = ComputeChild("--a: var(--a); color: var(--a);");

        // §3.3: the cyclic custom property is guaranteed-invalid → serializes empty.
        style.GetPropertyValue("--a").Should().BeEmpty();
        // §3.2: `color: var(--a)` is invalid-at-computed-value-time → behaves as
        // `unset`; color inherits, so it takes the parent's green.
        style.GetColor(PropertyId.Color).Should().Be(new Starling.Css.Values.CssColor(0, 128, 0));
    }

    [SpecFact]
    public void Indirect_cycle_through_chain_is_detected()
    {
        // --a: var(--b);  --b: var(--c);  --c: var(--a);   →   all three invalid.
        var style = ComputeChild(
            "--a: var(--b); --b: var(--c); --c: var(--a); color: var(--a);");

        style.GetPropertyValue("--a").Should().BeEmpty();
        style.GetPropertyValue("--b").Should().BeEmpty();
        style.GetPropertyValue("--c").Should().BeEmpty();
        style.GetColor(PropertyId.Color).Should().Be(new Starling.Css.Values.CssColor(0, 128, 0));
    }

    // Builds parent > child with separate declaration blocks and computes both,
    // so a test can check the cycle is evaluated per element.
    private static (ComputedStyle Parent, ComputedStyle Child) ComputeParentAndChild(
        string parentCss,
        string childCss)
    {
        var doc = new Document();
        var parent = doc.CreateElement("section");
        var child = doc.CreateElement("div");
        doc.AppendChild(parent);
        parent.AppendChild(child);

        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(
            "section { " + parentCss + " } div { " + childCss + " }"));
        return (engine.Compute(parent), engine.Compute(child));
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#defining-variables", section: "2")]
    [SpecFact]
    public void Child_reference_to_an_inherited_property_closes_no_cycle()
    {
        // §2: a custom property inherits its computed value, with var()
        // substituted on the parent. The child's --c: var(--a) reads the
        // inherited "blue", not the parent's references.
        var (parent, child) = ComputeParentAndChild(
            "--a: var(--b); --b: var(--c, blue); color: var(--a, red);",
            "--c: var(--a); color: var(--a, red);");

        parent.GetPropertyValue("--a").Should().Be("blue");
        parent.GetColor(PropertyId.Color).Should().Be(s_blue);

        child.GetPropertyValue("--a").Should().Be("blue");
        child.GetPropertyValue("--b").Should().Be("blue");
        child.GetPropertyValue("--c").Should().Be("blue");
        child.GetColor(PropertyId.Color).Should().Be(s_blue);
    }

    [Spec("css-variables-1", "https://www.w3.org/TR/css-variables-1/#defining-variables", section: "2")]
    [SpecFact]
    public void Child_override_does_not_change_an_inherited_substituted_value()
    {
        // --a computed to "red" on the parent. The child's own --b does not
        // reach into the value the child inherits.
        var (_, child) = ComputeParentAndChild(
            "--a: var(--b); --b: red;",
            "--b: blue; --c: var(--a); color: var(--c, blue);");

        child.GetPropertyValue("--a").Should().Be("red");
        child.GetPropertyValue("--c").Should().Be("red");
        child.GetColor(PropertyId.Color).Should().Be(s_red);
    }

    [SpecFact]
    public void Reference_inside_var_fallback_forms_cycle()
    {
        // §3.3: a var() in a fallback is a dependency edge even when the first
        // argument is undefined, so --a → --b → --a is a cycle.
        var style = ComputeChild(
            "--a: var(--undefined, var(--b)); --b: var(--a); color: var(--a, red);");

        style.GetPropertyValue("--a").Should().BeEmpty();
        style.GetPropertyValue("--b").Should().BeEmpty();
        style.GetColor(PropertyId.Color).Should().Be(s_red);
    }

    [SpecFact]
    public void Property_referencing_cyclic_property_is_not_itself_cyclic()
    {
        // --d depends on the self-referencing --a but is on no cycle. --a is
        // guaranteed-invalid, so --d takes the fallback and stays defined.
        var style = ComputeChild(
            "--a: var(--a); --d: var(--a, blue); color: var(--d, red);");

        style.GetPropertyValue("--a").Should().BeEmpty();
        style.GetPropertyValue("--d").Should().Be("blue");
        style.GetColor(PropertyId.Color).Should().Be(s_blue);
    }

    [SpecFact]
    public void Chain_declared_across_a_deep_tree_inherits_substituted_values()
    {
        // Each of twelve nested elements declares one link of the chain
        // --v11 → --v10 → … → --v0 = blue, and each link inherits as "blue".
        // The deepest element's --v0: var(--v11) reads its own --v11, which
        // reads the inherited --v10, so no cycle forms (§2, §3.3).
        const int depth = 12;
        var css = new System.Text.StringBuilder(".l0 { --v0: blue; }");
        for (var i = 1; i < depth; i++)
        {
            css.Append(System.Globalization.CultureInfo.InvariantCulture, $" .l{i} {{ --v{i}: var(--v{i - 1}); color: var(--v{i}, red); }}");
        }

        css.Append(System.Globalization.CultureInfo.InvariantCulture, $" .l{depth - 1} {{ --v0: var(--v{depth - 1}); }}");

        var doc = new Document();
        Node parent = doc;
        var levels = new List<Element>();
        for (var i = 0; i < depth; i++)
        {
            var element = doc.CreateElement("div");
            element.ClassList.Add($"l{i}");
            parent.AppendChild(element);
            levels.Add(element);
            parent = element;
        }

        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(css.ToString()));

        var aboveBottom = engine.Compute(levels[depth - 2]);
        aboveBottom.GetPropertyValue("--v0").Should().Be("blue");
        aboveBottom.GetPropertyValue("--v1").Should().Be("blue");
        aboveBottom.GetColor(PropertyId.Color).Should().Be(s_blue);

        var bottom = engine.Compute(levels[depth - 1]);
        for (var i = 0; i < depth; i++)
        {
            bottom.GetPropertyValue($"--v{i}").Should().Be("blue");
        }

        bottom.GetColor(PropertyId.Color).Should().Be(s_blue);
    }
}
