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

// Brings every computed style of a generated page up to date after one change,
// as a live page's box-tree build does: each iteration makes one change, marks
// the retained styles the change reaches, and then reads the style of every
// element through the page's retained cascade cache. FirstCascade styles the
// page from nothing.
[MemoryDiagnoser]
public class InteractionRestyleBench
{
    internal const string Css =
        "body { margin: 0; color: #111 } body.dark { background-color: #222 } ul { margin: 0; padding: 0 } "
        + "li { display: block; margin: 2px 4px; color: rgb(1, 2, 3); border: 1px solid #ccc } "
        + "li:hover { background-color: #eef; color: blue } li.on { font-weight: bold } li.on > span { color: red } "
        + "li[data-state=open] { padding-left: 8px } li:has(> span.hot) { outline: 1px solid red } "
        + "span { padding: 1px }";

    [Params(1_000, 10_000)]
    public int Items;

    private Document _doc = null!;
    private List<Element> _elements = null!;
    private Element _list = null!;
    private Element _body = null!;
    private Element _first = null!;
    private Element _second = null!;
    private StyleEngine _engine = null!;
    private CascadeCache _cache = null!;
    private StyleEngine.RuleInputs? _inputs;
    private bool _flip;

    [GlobalSetup]
    public void Setup()
    {
        var html = new StringBuilder("<body><ul>");
        for (var i = 0; i < Items; i++)
        {
            html.Append("<li data-n=\"").Append(i).Append("\"><span>item</span></li>");
        }

        _doc = HtmlParser.Parse(html.Append("</ul></body>").ToString());
        _elements = [.. _doc.Descendants().OfType<Element>()];
        _list = _doc.GetElementsByTagName("ul")[0]!;
        _body = _doc.Body!;
        var items = _doc.GetElementsByTagName("li");
        _first = items[10]!;
        _second = items[Items / 2]!;
        _engine = new StyleEngine(new CustomPropertyRegistry());
        _engine.AddStyleSheet(CssParser.ParseStyleSheet(Css));
        _engine.InteractionContext = new SelectorMatchContext { HoveredElement = _first };
        _cache = new CascadeCache();
        _doc.TryDrainStyleChanges(out _);
        StyleAll();
    }

    [Benchmark]
    public int FirstCascade()
    {
        _cache = new CascadeCache();
        _inputs = null;
        return StyleAll();
    }

    [Benchmark]
    public int HoverChange()
    {
        _flip = !_flip;
        _engine.InteractionContext = new SelectorMatchContext { HoveredElement = _flip ? _second : _first };
        return StyleAll();
    }

    [Benchmark]
    public int ClassToggle() => Toggle(_second, "class", "on");

    [Benchmark]
    public int BodyClassToggle() => Toggle(_body, "class", "dark");

    [Benchmark]
    public int AttributeChange() => Toggle(_second, "data-state", "open");

    [Benchmark]
    public int InsertNode()
    {
        _flip = !_flip;
        if (_flip)
        {
            var item = _doc.CreateElement("li");
            item.AppendChild(_doc.CreateElement("span"));
            _list.InsertBefore(item, _second);
        }
        else
        {
            _list.RemoveChild(_second.PreviousSibling!);
        }

        return StyleAll();
    }

    [Benchmark]
    public int HasChange() => Toggle(_second.FirstElementChild!, "class", "hot");

    private int Toggle(Element element, string name, string value)
    {
        _flip = !_flip;
        if (_flip)
        {
            element.SetAttribute(name, value);
        }
        else
        {
            element.RemoveAttribute(name);
        }

        return StyleAll();
    }

    private int StyleAll()
    {
        var complete = _doc.TryDrainStyleChanges(out var changes);
        if (_inputs is { } inputs)
        {
            _engine.InvalidateSince(_cache, _doc, inputs, complete, changes);
        }

        _engine.PrecomputeTree(_doc.DocumentElement!, _cache);
        _inputs = _engine.CaptureRuleInputs();
        var styled = 0;
        foreach (var element in _elements)
        {
            styled += _engine.Compute(element, context: null, _cache) is null ? 0 : 1;
        }

        return styled;
    }
}
