// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssCascade5;

/// <summary>A cascade cache under hover, focus and class changes computes the
/// styles a cascade without a cache computes.</summary>
[TestClass]
public sealed class InteractionCascadeCacheTests
{
    private const string Css =
        "li { color: rgb(1, 2, 3) } li:hover { color: blue } li:hover > span { color: green } "
        + "li:focus { outline-width: 3px; outline-style: solid } ul:focus-within > li { margin-left: 5px } "
        + "li.on { font-weight: 700 } li.on + li { color: red } li:target { background-color: lime } "
        + "li:active span { padding-left: 7px }";

    private static readonly string[] Properties =
        ["color", "outline-width", "margin-left", "font-weight", "background-color", "padding-left"];

    [Spec("css-cascade-5", "https://www.w3.org/TR/css-cascade-5/#cascading", section: "6")]
    [SpecFact]
    public void Cached_styles_match_uncached_styles_after_each_interaction_change()
    {
        var doc = List(30);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(Css));
        var items = doc.GetElementsByTagName("li");

        Check(engine, doc, new SelectorMatchContext { HoveredElement = items[3] });
        Check(engine, doc, new SelectorMatchContext { HoveredElement = items[20] });
        Check(engine, doc, new SelectorMatchContext { HoveredElement = items[20], FocusedElement = items[5] });
        Check(engine, doc, new SelectorMatchContext { ActiveElement = items[7], TargetElement = items[8] });

        items[11]!.SetAttribute("class", "on");
        Check(engine, doc, new SelectorMatchContext { HoveredElement = items[11] });
        items[11]!.RemoveAttribute("class");
        Check(engine, doc, new SelectorMatchContext { HoveredElement = items[11] });
    }

    [Spec("css-cascade-5", "https://www.w3.org/TR/css-cascade-5/#cascading", section: "6")]
    [SpecFact]
    public void A_cache_filled_under_one_hover_state_does_not_answer_for_another()
    {
        var doc = List(2);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(Css));
        var a = doc.GetElementById("i0")!;
        var span = a.FirstElementChild!;
        var cache = new CascadeCache();
        engine.PrecomputeTree(doc.DocumentElement!, cache, new SelectorMatchContext { HoveredElement = a });

        var other = new SelectorMatchContext { HoveredElement = doc.GetElementById("i1") };

        engine.Compute(span, other, cache).GetPropertyValue("color")
            .Should().Be(engine.Compute(span, other, cache: null).GetPropertyValue("color"));
    }

    [Spec("selectors-4", "https://www.w3.org/TR/selectors-4/#relational", section: "14.1")]
    [SpecFact]
    public void A_has_match_follows_a_tree_change_under_the_same_interaction_state()
    {
        var doc = List(40);
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet("li { color: rgb(1, 2, 3) } li:has(> span.hot) { color: red }"));
        var item = doc.GetElementById("i30")!;
        engine.InteractionContext = new SelectorMatchContext { HoveredElement = doc.GetElementById("i0") };
        engine.PrecomputeTree(doc.DocumentElement!, new CascadeCache());

        item.FirstElementChild!.SetAttribute("class", "hot");
        var cache = new CascadeCache();
        engine.PrecomputeTree(doc.DocumentElement!, cache);

        engine.Compute(item, context: null, cache).GetPropertyValue("color").Should().Be("rgb(255, 0, 0)");
    }

    private static Document List(int count)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var list = doc.CreateElement("ul");
        doc.AppendChild(html);
        html.AppendChild(list);
        for (var i = 0; i < count; i++)
        {
            var item = doc.CreateElement("li");
            item.SetAttribute("id", $"i{i}");
            item.AppendChild(doc.CreateElement("span"));
            list.AppendChild(item);
        }

        return doc;
    }

    private static void Check(StyleEngine engine, Document doc, SelectorMatchContext context)
    {
        engine.InteractionContext = context;
        var cache = new CascadeCache();
        engine.PrecomputeTree(doc.DocumentElement!, cache);
        foreach (var element in doc.Descendants().OfType<Element>())
        {
            var cached = engine.Compute(element, context: null, cache);
            var uncached = engine.Compute(element, context, cache: null);
            foreach (var property in Properties)
            {
                cached.GetPropertyValue(property).Should().Be(uncached.GetPropertyValue(property), $"{property} of {element.Id}");
            }
        }
    }
}
