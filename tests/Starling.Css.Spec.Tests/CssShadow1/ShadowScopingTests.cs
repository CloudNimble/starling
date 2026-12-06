// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssShadow1;

/// <summary>
/// <see href="https://drafts.csswg.org/css-shadow-1/">CSS Shadow Module Level 1</see>:
/// style sheets scoped to a shadow tree, <c>:host</c>, the cascade context rule
/// and inheritance through the flat tree, via <c>StyleEngine.Compute</c>.
/// </summary>
[TestClass]
[Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/")]
public sealed class ShadowScopingTests
{
    private static readonly Starling.Css.Values.CssColor Red = new(255, 0, 0);
    private static readonly Starling.Css.Values.CssColor Green = new(0, 128, 0);
    private static readonly Starling.Css.Values.CssColor Blue = new(0, 0, 255);
    private static readonly Starling.Css.Values.CssColor Black = new(0, 0, 0);

    private static readonly ShadowRootInit Open = new()
    {
        Mode = ShadowRootMode.Open,
        DelegatesFocus = false,
        SlotAssignment = SlotAssignmentMode.Named,
        Clonable = false,
        Serializable = false,
    };

    private static StyleEngine NoUa() => new(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);

    private static StyleSheet Sheet(string css) => CssParser.ParseStyleSheet(css);

    private static (Document Doc, Element Body) MakeDocument()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        return (doc, body);
    }

    private static Element Append(Node parent, string tag, string? id = null)
    {
        var element = parent.OwnerDocument!.CreateElement(tag);
        if (id is not null)
        {
            element.Id = id;
        }

        parent.AppendChild(element);
        return element;
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#selectors-data-model", section: "3.2.1")]
    [SpecFact]
    public void A_shadow_sheet_applies_only_inside_its_shadow_tree()
    {
        var (_, body) = MakeDocument();
        var lightP = Append(body, "p");
        var host = Append(body, "div");
        var hostChild = Append(host, "p");
        var root = host.AttachShadow(Open);
        var shadowP = Append(root, "p");
        var nested = Append(Append(root, "section"), "p");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("p { color: blue; }"), root);

        engine.Compute(shadowP).GetColor(PropertyId.Color).Should().Be(Blue);
        engine.Compute(nested).GetColor(PropertyId.Color).Should().Be(Blue);
        engine.Compute(lightP).GetColor(PropertyId.Color).Should().Be(Black);
        engine.Compute(hostChild).GetColor(PropertyId.Color).Should().Be(Black, "a child of the host is in the document tree");
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#selectors-data-model", section: "3.2.1")]
    [SpecFact]
    public void Document_sheets_do_not_match_elements_inside_a_shadow_tree()
    {
        var (_, body) = MakeDocument();
        body.SetAttribute("class", "theme");
        var host = Append(body, "div", "host");
        var root = host.AttachShadow(Open);
        var shadowP = Append(root, "p", "inner");
        shadowP.SetAttribute("class", "c");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("""
            p { margin-left: 7px; }
            #inner { margin-left: 8px; }
            .c { margin-left: 9px; }
            * { margin-top: 3px; }
            .theme p, #host p, div > p, body p { margin-right: 5px; }
            """));

        var style = engine.Compute(shadowP);
        style.GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        style.GetLength(PropertyId.MarginTop).Value.Should().Be(0);
        style.GetLength(PropertyId.MarginRight).Value.Should().Be(0);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#selectors-data-model", section: "3.2.1")]
    [SpecFact]
    public void User_agent_and_user_sheets_apply_inside_a_shadow_tree()
    {
        var (_, body) = MakeDocument();
        var root = Append(body, "div").AttachShadow(Open);
        var style = Append(root, "style");
        var div = Append(root, "div");
        var span = Append(root, "span");

        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet("span { margin-left: 4px; }", StyleOrigin.User));

        engine.Compute(style).Get(PropertyId.Display).Should().Be(new CssKeyword("none"));
        engine.Compute(div).Get(PropertyId.Display).Should().Be(new CssKeyword("block"));
        engine.Compute(span).GetLength(PropertyId.MarginLeft).Value.Should().Be(4);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#selectors-data-model", section: "3.2.1")]
    [SpecFact]
    public void Two_shadow_trees_with_identical_elements_keep_their_own_styles_through_a_shared_cache()
    {
        var (_, body) = MakeDocument();
        var firstRoot = Append(body, "div").AttachShadow(Open);
        var secondRoot = Append(body, "div").AttachShadow(Open);
        var bareRoot = Append(body, "div").AttachShadow(Open);
        var first = Append(firstRoot, "p");
        var second = Append(secondRoot, "p");
        var bare = Append(bareRoot, "p");
        var light = Append(body, "p");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("p { color: red; }"), firstRoot);
        engine.AddStyleSheet(Sheet("p { color: blue; }"), secondRoot);

        var cache = new CascadeCache();
        engine.PrecomputeTree(body, cache);

        engine.Compute(first, context: null, cache).GetColor(PropertyId.Color).Should().Be(Red);
        engine.Compute(second, context: null, cache).GetColor(PropertyId.Color).Should().Be(Blue);
        engine.Compute(bare, context: null, cache).GetColor(PropertyId.Color).Should().Be(Black);
        engine.Compute(light, context: null, cache).GetColor(PropertyId.Color).Should().Be(Black);

        // The other order of first use must not change the answer.
        var reversed = new CascadeCache();
        engine.Compute(light, context: null, reversed).GetColor(PropertyId.Color).Should().Be(Black);
        engine.Compute(bare, context: null, reversed).GetColor(PropertyId.Color).Should().Be(Black);
        engine.Compute(second, context: null, reversed).GetColor(PropertyId.Color).Should().Be(Blue);
        engine.Compute(first, context: null, reversed).GetColor(PropertyId.Color).Should().Be(Red);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#host-selector", section: "3.2.3")]
    [SpecFact]
    public void Two_identical_hosts_take_the_host_rules_of_their_own_shadow_trees_through_a_shared_cache()
    {
        var (_, body) = MakeDocument();
        var first = Append(body, "div");
        var second = Append(body, "div");
        var plain = Append(body, "div");
        var firstRoot = first.AttachShadow(Open);
        var secondRoot = second.AttachShadow(Open);

        var engine = NoUa();
        engine.AddStyleSheet(Sheet(":host { color: red; }"), firstRoot);
        engine.AddStyleSheet(Sheet(":host { color: blue; }"), secondRoot);

        var cache = new CascadeCache();
        engine.PrecomputeTree(body, cache);

        engine.Compute(first, context: null, cache).GetColor(PropertyId.Color).Should().Be(Red);
        engine.Compute(second, context: null, cache).GetColor(PropertyId.Color).Should().Be(Blue);
        engine.Compute(plain, context: null, cache).GetColor(PropertyId.Color).Should().Be(Black);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#host-selector", section: "3.2.3")]
    [SpecFact]
    public void Host_matches_the_shadow_host_only_from_a_sheet_of_its_shadow_tree()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div", "host");
        var other = Append(body, "div");
        var root = host.AttachShadow(Open);
        var inner = Append(root, "div");
        var innerHost = Append(root, "section");
        innerHost.AttachShadow(Open);

        var engine = NoUa();
        engine.AddStyleSheet(Sheet(":host { margin-top: 2px; }"));
        engine.AddStyleSheet(Sheet(":host { margin-left: 6px; }"), root);

        engine.Compute(host).GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        engine.Compute(host).GetLength(PropertyId.MarginTop).Value.Should().Be(0, ":host matches nothing outside a shadow tree context");
        engine.Compute(other).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        engine.Compute(inner).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        engine.Compute(innerHost).GetLength(PropertyId.MarginLeft).Value.Should().Be(0, "the sheet belongs to the outer shadow tree");
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#host-element-in-tree", section: "3.2.2")]
    [SpecFact]
    public void The_host_is_featureless_to_every_other_selector_of_its_shadow_tree()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div", "host");
        host.SetAttribute("class", "c");
        var before = Append(body, "p");
        body.InsertBefore(before, host);
        var root = host.AttachShadow(Open);

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("""
            div, #host, .c, *, [id], :not(span), :first-child, div:host, :host.c, .c:host, body :host, p + :host {
              margin-left: 6px;
            }
            """), root);

        engine.Compute(host).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#host-element-in-tree", section: "3.2.2")]
    [SpecFact]
    public void The_host_stands_in_for_the_shadow_root_in_selectors_of_its_shadow_tree()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var root = host.AttachShadow(Open);
        var child = Append(root, "p");
        var grandchild = Append(Append(root, "section"), "p");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("""
            :host > p { margin-left: 6px; }
            :host p { margin-right: 4px; }
            div p, body p, div > p { margin-top: 9px; }
            """), root);

        var childStyle = engine.Compute(child);
        childStyle.GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        childStyle.GetLength(PropertyId.MarginRight).Value.Should().Be(4);
        childStyle.GetLength(PropertyId.MarginTop).Value.Should().Be(0);
        var grandchildStyle = engine.Compute(grandchild);
        grandchildStyle.GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        grandchildStyle.GetLength(PropertyId.MarginRight).Value.Should().Be(4);
    }

    [Spec("css-cascade-5", "https://drafts.csswg.org/css-cascade-5/#cascade-context", section: "6.1")]
    [SpecFact]
    public void For_normal_declarations_the_outer_context_wins_over_host_rules()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var root = host.AttachShadow(Open);

        var engine = NoUa();
        // The :host rule has the higher specificity and comes later.
        engine.AddStyleSheet(Sheet("div { color: red; }"));
        engine.AddStyleSheet(Sheet(":host { color: blue; margin-left: 6px; }"), root);

        var style = engine.Compute(host);
        style.GetColor(PropertyId.Color).Should().Be(Red);
        style.GetLength(PropertyId.MarginLeft).Value.Should().Be(6, "the document sets no margin");
    }

    [Spec("css-cascade-5", "https://drafts.csswg.org/css-cascade-5/#cascade-context", section: "6.1")]
    [SpecFact]
    public void For_important_declarations_the_inner_context_wins_over_document_rules()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div", "host");
        var root = host.AttachShadow(Open);

        var engine = NoUa();
        engine.AddStyleSheet(Sheet(":host { color: blue !important; margin-left: 6px; }"), root);
        // The document rule has the higher specificity and comes later.
        engine.AddStyleSheet(Sheet("#host { color: red !important; margin-left: 1px !important; }"));

        var style = engine.Compute(host);
        style.GetColor(PropertyId.Color).Should().Be(Blue);
        style.GetLength(PropertyId.MarginLeft).Value.Should().Be(1, "an important declaration beats a normal one of any context");
    }

    [Spec("css-cascade-5", "https://drafts.csswg.org/css-cascade-5/#cascade-context", section: "6.1")]
    [SpecFact]
    public void The_style_attribute_of_the_host_belongs_to_the_outer_context()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        host.SetAttribute("style", "color: green; margin-left: 2px !important");
        var root = host.AttachShadow(Open);

        var engine = NoUa();
        engine.AddStyleSheet(Sheet(":host { color: blue; margin-left: 6px !important; }"), root);

        var style = engine.Compute(host);
        style.GetColor(PropertyId.Color).Should().Be(Green);
        style.GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
    }

    [Spec("css-cascade-5", "https://drafts.csswg.org/css-cascade-5/#layering", section: "6.4")]
    [SpecFact]
    public void Layers_of_a_shadow_sheet_do_not_reorder_the_layers_of_the_document()
    {
        var (_, body) = MakeDocument();
        var root = Append(body, "div").AttachShadow(Open);
        var shadowP = Append(root, "p");
        var lightP = Append(body, "p");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("@layer second, first; @layer first { p { color: red; } } @layer second { p { color: blue; } }"), root);
        engine.AddStyleSheet(Sheet("@layer first { p { color: red; } } @layer second { p { color: blue; } }"));

        engine.Compute(shadowP).GetColor(PropertyId.Color).Should().Be(Red);
        engine.Compute(lightP).GetColor(PropertyId.Color).Should().Be(Blue);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#flattening", section: "4.1")]
    [Spec("css-cascade-5", "https://drafts.csswg.org/css-cascade-5/#inheriting", section: "7.2")]
    [SpecFact]
    public void Inheritance_follows_the_flat_tree()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var slotted = Append(host, "p");
        var named = Append(host, "b");
        named.SetAttribute("slot", "named");
        var unslotted = Append(host, "i");
        unslotted.SetAttribute("slot", "missing");
        var root = host.AttachShadow(Open);
        var shadowChild = Append(root, "span");
        var wrapper = Append(root, "section");
        var slot = Append(wrapper, "slot");
        var namedSlot = Append(root, "slot");
        namedSlot.SetAttribute("name", "named");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("div { color: red; }"));
        engine.AddStyleSheet(Sheet("section { color: green; } slot[name] { color: blue; } :host { --gap: 5px; } span { margin-left: var(--gap); }"), root);

        var cache = new CascadeCache();
        engine.PrecomputeTree(body, cache);

        engine.Compute(shadowChild, context: null, cache).GetColor(PropertyId.Color).Should().Be(Red, "a shadow child inherits from the host");
        engine.Compute(shadowChild, context: null, cache).GetLength(PropertyId.MarginLeft).Value.Should().Be(5);
        engine.Compute(slotted, context: null, cache).GetColor(PropertyId.Color).Should().Be(Green, "a slotted child inherits from its slot");
        engine.Compute(named, context: null, cache).GetColor(PropertyId.Color).Should().Be(Blue);
        engine.Compute(unslotted, context: null, cache).GetColor(PropertyId.Color).Should().Be(Red);
        engine.Compute(slotted).GetColor(PropertyId.Color).Should().Be(Green);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#slots-in-shadow-tree", section: "4.1.1")]
    [SpecFact]
    public void Slots_compute_to_display_contents_unless_a_rule_overrides_it()
    {
        var (_, body) = MakeDocument();
        var root = Append(body, "div").AttachShadow(Open);
        var slot = Append(root, "slot");
        var boxed = Append(root, "slot");
        boxed.SetAttribute("class", "boxed");

        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(Sheet(".boxed { display: block; }"), root);

        engine.Compute(slot).Get(PropertyId.Display).Should().Be(new CssKeyword("contents"));
        engine.Compute(boxed).Get(PropertyId.Display).Should().Be(new CssKeyword("block"));
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#host-selector", section: "3.2.3")]
    [SpecFact]
    public void Host_function_and_host_context_match_the_host_from_inside_its_shadow_tree()
    {
        var (_, body) = MakeDocument();
        body.SetAttribute("class", "theme");
        var host = Append(body, "div");
        host.SetAttribute("class", "c");
        var root = host.AttachShadow(Open);

        var engine = NoUa();
        var inner = Append(root, "p");
        engine.AddStyleSheet(Sheet("""
            :host(.c) { margin-left: 6px; } :host-context(.theme) { margin-top: 3px; } :host(.other) { margin-right: 9px; }
            :host(div.c) p { margin-left: 4px; } :host-context(body.theme) p { margin-top: 2px; } :host(.c) { padding-left: 1px; }
            div:host(.c) { padding-left: 9px; } :host-context(.other) { margin-bottom: 5px; }
            """), root);

        var style = engine.Compute(host);
        style.GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        style.GetLength(PropertyId.MarginTop).Value.Should().Be(3);
        style.GetLength(PropertyId.MarginRight).Value.Should().Be(0);
        style.GetLength(PropertyId.MarginBottom).Value.Should().Be(0);
        style.GetLength(PropertyId.PaddingLeft).Value.Should().Be(1, "the host is featureless to a type selector beside :host()");
        engine.Compute(inner).GetLength(PropertyId.MarginLeft).Value.Should().Be(4);
        engine.Compute(inner).GetLength(PropertyId.MarginTop).Value.Should().Be(2);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#slotted-pseudo", section: "3.2.4")]
    [SpecFact]
    public void Slotted_selects_the_elements_assigned_to_a_slot()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var slotted = Append(host, "p");
        var other = Append(host, "span");
        var root = host.AttachShadow(Open);
        Append(root, "slot");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("::slotted(p) { margin-left: 6px; }"), root);

        engine.Compute(slotted).GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        engine.Compute(other).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#part", section: "5.4")]
    [SpecFact]
    public void Part_selects_a_named_shadow_element_from_the_host_tree()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var root = host.AttachShadow(Open);
        var part = Append(root, "span");
        part.SetAttribute("part", "label");
        var plain = Append(root, "span");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("div::part(label) { margin-left: 6px; }"));

        engine.Compute(part).GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        engine.Compute(plain).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#slotted-pseudo", section: "3.2.4")]
    [SpecFact]
    public void Slotted_does_not_select_fallback_content_or_unassigned_children()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var assigned = Append(host, "p");
        assigned.SetAttribute("slot", "s");
        var unassigned = Append(host, "p");
        unassigned.SetAttribute("slot", "missing");
        var root = host.AttachShadow(Open);
        var named = Append(root, "slot");
        named.SetAttribute("name", "s");
        var empty = Append(root, "slot");
        empty.SetAttribute("name", "t");
        var fallback = Append(empty, "p");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("::slotted(*) { margin-left: 6px; } slot[name=t]::slotted(p) { margin-top: 2px; }"), root);

        engine.Compute(assigned).GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        engine.Compute(unassigned).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        engine.Compute(fallback).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        engine.Compute(fallback).GetLength(PropertyId.MarginTop).Value.Should().Be(0);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#slotted-pseudo", section: "3.2.4")]
    [Spec("css-cascade-5", "https://www.w3.org/TR/css-cascade-5/#cascade-context", section: "6.1")]
    [SpecFact]
    public void Slotted_rules_take_their_specificity_and_lose_normal_declarations_to_the_outer_tree()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var p = Append(host, "p");
        p.SetAttribute("class", "c");
        var root = host.AttachShadow(Open);
        Append(root, "slot");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("p { margin-left: 1px; margin-top: 1px !important; }"));
        engine.AddStyleSheet(Sheet("""
            ::slotted(p.c) { margin-right: 4px; padding-left: 4px; }
            ::slotted(p) { margin-right: 3px; margin-left: 6px; margin-top: 6px !important; }
            slot::slotted(p) { padding-left: 5px; }
            """), root);

        var style = engine.Compute(p);
        style.GetLength(PropertyId.MarginRight).Value.Should().Be(4, "::slotted(p.c) is more specific than ::slotted(p)");
        style.GetLength(PropertyId.PaddingLeft).Value.Should().Be(4, "::slotted(p.c) outweighs slot::slotted(p)");
        style.GetLength(PropertyId.MarginLeft).Value.Should().Be(1, "the outer tree wins for normal declarations");
        style.GetLength(PropertyId.MarginTop).Value.Should().Be(6, "the inner tree wins for important declarations");
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#slotted-pseudo", section: "3.2.4")]
    [SpecFact]
    public void Slotted_selects_elements_assigned_through_nested_slots()
    {
        // <div>#shadow(<section>#shadow(<slot/>)<slot/></section>)<p/></div>
        var (_, body) = MakeDocument();
        var outerHost = Append(body, "div");
        var p = Append(outerHost, "p");
        var outerRoot = outerHost.AttachShadow(Open);
        var innerHost = Append(outerRoot, "section");
        var outerSlot = Append(innerHost, "slot");
        var innerRoot = innerHost.AttachShadow(Open);
        Append(innerRoot, "slot");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("::slotted(p) { margin-left: 3px; margin-top: 3px; }"), outerRoot);
        engine.AddStyleSheet(Sheet("::slotted(p) { margin-left: 7px; } ::slotted(slot) { margin-right: 2px; }"), innerRoot);

        engine.Compute(p).GetLength(PropertyId.MarginLeft).Value.Should().Be(3, "the outer slot's tree comes first in shadow-including order");
        engine.Compute(p).GetLength(PropertyId.MarginTop).Value.Should().Be(3);
        engine.Compute(outerSlot).GetLength(PropertyId.MarginRight).Value.Should().Be(2);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#part", section: "5.4")]
    [SpecFact]
    public void Part_with_several_names_selects_elements_that_carry_them_all()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div", "h");
        var root = host.AttachShadow(Open);
        var both = Append(root, "span");
        both.SetAttribute("part", "tab active");
        var one = Append(root, "span");
        one.SetAttribute("part", "tab");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("#h::part(active tab) { margin-left: 6px; } #h::part(tab) { margin-top: 2px; } span::part(tab) { margin-right: 9px; }"));

        engine.Compute(both).GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        engine.Compute(one).GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        engine.Compute(one).GetLength(PropertyId.MarginTop).Value.Should().Be(2);
        engine.Compute(one).GetLength(PropertyId.MarginRight).Value.Should().Be(0, "the originating element is the host");
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#exportparts-attr", section: "5.2")]
    [SpecFact]
    public void Exportparts_forwards_and_renames_the_parts_of_a_nested_shadow_tree()
    {
        // <div id=h>#shadow(<section exportparts="inner:outer, kept">#shadow(<span part=inner/><em part=kept/><b part=hidden/>)</section>)</div>
        var (_, body) = MakeDocument();
        var host = Append(body, "div", "h");
        var root = host.AttachShadow(Open);
        var nested = Append(root, "section");
        nested.SetAttribute("exportparts", "inner:outer, kept");
        var nestedRoot = nested.AttachShadow(Open);
        var span = Append(nestedRoot, "span");
        span.SetAttribute("part", "inner");
        var em = Append(nestedRoot, "em");
        em.SetAttribute("part", "kept");
        var hidden = Append(nestedRoot, "b");
        hidden.SetAttribute("part", "hidden");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("#h::part(outer) { margin-left: 6px; } #h::part(inner) { margin-top: 6px; } #h::part(kept) { margin-right: 6px; } #h::part(hidden) { margin-bottom: 6px; }"));
        engine.AddStyleSheet(Sheet("section::part(inner) { padding-left: 2px; } :host::part(outer) { padding-top: 3px; }"), root);

        engine.Compute(span).GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        engine.Compute(span).GetLength(PropertyId.MarginTop).Value.Should().Be(0, "the outer tree knows the part by its new name only");
        engine.Compute(span).GetLength(PropertyId.PaddingLeft).Value.Should().Be(2);
        engine.Compute(span).GetLength(PropertyId.PaddingTop).Value.Should().Be(3, ":host::part() selects the host's own part map");
        engine.Compute(em).GetLength(PropertyId.MarginRight).Value.Should().Be(6);
        engine.Compute(hidden).GetLength(PropertyId.MarginBottom).Value.Should().Be(0);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#part", section: "5.4")]
    [Spec("css-cascade-5", "https://www.w3.org/TR/css-cascade-5/#cascade-context", section: "6.1")]
    [SpecFact]
    public void Part_rules_win_normal_declarations_and_lose_important_ones_to_the_shadow_tree()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var root = host.AttachShadow(Open);
        var part = Append(root, "span");
        part.SetAttribute("part", "label");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("div::part(label) { margin-left: 6px; margin-top: 6px !important; }"));
        engine.AddStyleSheet(Sheet("#x, span { margin-left: 2px; margin-top: 2px !important; }"), root);

        engine.Compute(part).GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        engine.Compute(part).GetLength(PropertyId.MarginTop).Value.Should().Be(2);
    }

    [Spec("css-shadow-1", "https://drafts.csswg.org/css-shadow-1/#part", section: "5.4")]
    [SpecFact]
    public void Pseudo_classes_after_part_test_the_part_and_structural_ones_are_invalid()
    {
        var (_, body) = MakeDocument();
        var host = Append(body, "div");
        var root = host.AttachShadow(Open);
        var part = Append(root, "button");
        part.SetAttribute("part", "label");

        var engine = NoUa();
        engine.AddStyleSheet(Sheet("""
            div::part(label):hover { margin-left: 6px; }
            div::part(label):focus { margin-top: 6px; }
            div::part(label):first-child { margin-right: 6px; }
            div:hover::part(label) { margin-bottom: 4px; }
            """));

        var plain = engine.Compute(part, new Starling.Css.Selectors.SelectorMatchContext());
        plain.GetLength(PropertyId.MarginLeft).Value.Should().Be(0);
        var hovered = engine.Compute(part, new Starling.Css.Selectors.SelectorMatchContext { HoveredElement = part });
        hovered.GetLength(PropertyId.MarginLeft).Value.Should().Be(6);
        hovered.GetLength(PropertyId.MarginRight).Value.Should().Be(0);
        var focused = engine.Compute(part, new Starling.Css.Selectors.SelectorMatchContext { FocusedElement = part });
        focused.GetLength(PropertyId.MarginTop).Value.Should().Be(6);
        engine.Compute(part, new Starling.Css.Selectors.SelectorMatchContext { HoveredElement = host })
            .GetLength(PropertyId.MarginBottom).Value.Should().Be(4);
    }
}
