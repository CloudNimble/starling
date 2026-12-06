// SPDX-License-Identifier: Apache-2.0
using System.Text;
using BenchmarkDotNet.Attributes;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Html;
using Starling.Css.PropertiesValues;

namespace Starling.Bench;

// Full-tree cascade of 1,000 list items that share one rule. The rule sets the
// same values literally or through var(), so the gap is the cost of
// substituting and parsing at computed-value time.
[MemoryDiagnoser]
public class VarSubstitutionBench
{
    private const string Literal =
        "li { clip-path: inset(4px 0 4px 0 round 3px); text-shadow: 1px 1px 0 #f00; margin: 2px 4px; border: 1px solid rgb(1, 2, 3); }";

    private const string WithVar =
        ":root { --x: 4px; --s: 1px 1px 0 #f00; --m: 2px 4px; --c: rgb(1, 2, 3); } "
        + "li { clip-path: inset(var(--x) 0 var(--x) 0 round 3px); text-shadow: var(--s); margin: var(--m); border: 1px solid var(--c); }";

    private Document _doc = null!;
    private StyleSheet _literal = null!;
    private StyleSheet _withVar = null!;

    [GlobalSetup]
    public void Setup()
    {
        var html = new StringBuilder("<ul>");
        for (var i = 0; i < 1000; i++)
        {
            html.Append("<li data-n=\"").Append(i).Append("\">item</li>");
        }

        _doc = HtmlParser.Parse(html.Append("</ul>").ToString());
        _literal = CssParser.ParseStyleSheet(Literal);
        _withVar = CssParser.ParseStyleSheet(WithVar);
    }

    [Benchmark(Baseline = true)]
    public int PrecomputeTree_Literal() => Precompute(_literal);

    [Benchmark]
    public int PrecomputeTree_Var() => Precompute(_withVar);

    private int Precompute(StyleSheet sheet)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(sheet);
        var cache = new CascadeCache();
        engine.PrecomputeTree(_doc.DocumentElement!, cache);
        return cache.Count;
    }
}
