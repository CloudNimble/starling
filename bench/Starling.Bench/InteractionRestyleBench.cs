// SPDX-License-Identifier: Apache-2.0
using System.Text;
using BenchmarkDotNet.Attributes;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Selectors;
using Starling.Dom;
using Starling.Html;
using Starling.Css.PropertiesValues;

namespace Starling.Bench;

// Brings every computed style of a 1,000-item page up to date after one
// interaction change, as a live page's box-tree build does: each iteration
// moves the hover between two items, or toggles a class on one item, and then
// reads the style of every element through a cascade cache.
[MemoryDiagnoser]
public class InteractionRestyleBench
{
    private const string Css =
        "ul { margin: 0; padding: 0 } li { display: block; margin: 2px 4px; color: rgb(1, 2, 3); border: 1px solid #ccc } "
        + "li:hover { background-color: #eef; color: blue } li.on { font-weight: bold } li.on > span { color: red } "
        + "span { padding: 1px }";

    private Document _doc = null!;
    private StyleSheet _sheet = null!;
    private List<Element> _elements = null!;
    private Element _first = null!;
    private Element _second = null!;
    private StyleEngine _engine = null!;
    private CascadeCache _cache = null!;
    private bool _flip;

    [GlobalSetup]
    public void Setup()
    {
        var html = new StringBuilder("<ul>");
        for (var i = 0; i < 1000; i++)
        {
            html.Append("<li data-n=\"").Append(i).Append("\"><span>item</span></li>");
        }

        _doc = HtmlParser.Parse(html.Append("</ul>").ToString());
        _sheet = CssParser.ParseStyleSheet(Css);
        _elements = [.. _doc.Descendants().OfType<Element>()];
        var items = _doc.GetElementsByTagName("li");
        _first = items[10]!;
        _second = items[500]!;
        _engine = new StyleEngine(new CustomPropertyRegistry());
        _engine.AddStyleSheet(_sheet);
        _engine.InteractionContext = new SelectorMatchContext { HoveredElement = _first };
        _cache = new CascadeCache();
        StyleAll();
    }

    [Benchmark]
    public int HoverChange()
    {
        _flip = !_flip;
        _engine.InteractionContext = new SelectorMatchContext { HoveredElement = _flip ? _second : _first };
        return StyleAll();
    }

    [Benchmark]
    public int ClassToggle()
    {
        _flip = !_flip;
        if (_flip)
        {
            _second.SetAttribute("class", "on");
        }
        else
        {
            _second.RemoveAttribute("class");
        }

        return StyleAll();
    }

    private int StyleAll()
    {
        _cache = new CascadeCache();
        _engine.PrecomputeTree(_doc.DocumentElement!, _cache);
        var styled = 0;
        foreach (var element in _elements)
        {
            styled += _engine.Compute(element, context: null, _cache) is null ? 0 : 1;
        }

        return styled;
    }
}
