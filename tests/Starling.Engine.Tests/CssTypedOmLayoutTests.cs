// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

[TestClass]
public sealed class CssTypedOmLayoutTests
{
    private const string Page = """
        <!doctype html><html><head><style>#box { width: 50px; height: 10px }</style></head>
        <body><div id="box"></div><p id="out">?</p>
        <script>
            var box = document.getElementById('box');
            var log = [];
            box.attributeStyleMap.set('width', CSS.px(120));
            log.push(getComputedStyle(box).width);
            var computed = box.computedStyleMap();
            var width = computed.get('width');
            log.push(width instanceof CSSUnitValue, width.value, width.unit);
            log.push(computed.get('display') instanceof CSSKeywordValue, computed.get('display').value);
            box.attributeStyleMap.delete('width');
            log.push(getComputedStyle(box).width);
            document.getElementById('out').textContent = log.join(' ');
        </script></body></html>
        """;

    private const string CustomPage = """
        <!doctype html><html><head><style>#box { --b: 2; --a: 1 }</style></head>
        <body><div id="box" style="--d: 4; color: red"></div><p id="out">?</p>
        <script>
            var box = document.getElementById('box');
            box.attributeStyleMap.set('--c', '3');
            var computed = [...box.computedStyleMap().keys()];
            var declared = [...box.attributeStyleMap.keys()];
            document.getElementById('out').textContent = [
                computed.filter(name => name.startsWith('--')).join(','),
                computed.slice(-4).join(','),
                declared.join(','),
                box.computedStyleMap().get('--a').toString()].join(' ');
        </script></body></html>
        """;

    [Spec("css-typed-om-1", "https://drafts.css-houdini.org/css-typed-om-1/#the-stylepropertymap", section: "3")]
    [SpecFact]
    public async Task Computed_and_declared_maps_iterate_custom_properties_last_in_code_point_order() =>
        (await Render(CustomPage)).Should().Be("--a,--b,--c,--d --a,--b,--c,--d color,--c,--d 1");

    [Spec("css-typed-om-1", "https://drafts.css-houdini.org/css-typed-om-1/#declared-stylepropertymap-objects", section: "3.2")]
    [SpecFact]
    public async Task AttributeStyleMap_writes_change_computed_style_and_computedStyleMap_reifies_it() =>
        (await Render(Page)).Should().Be("120px true 120 px true block 50px");

    private static async Task<string> Render(string html)
    {
        var engine = new StarlingEngine();
        var fixture = Path.Combine(Path.GetTempPath(), $"starling-typedom-{Guid.NewGuid():N}.html");
        try
        {
            File.WriteAllText(fixture, html);
            var laid = await engine.LayoutPageAsync(
                new Uri(fixture).AbsoluteUri,
                new RenderOptions(new ViewportSize(300, 300), FontSize: 16f),
                CancellationToken.None);

            laid.IsOk.Should().BeTrue(laid.IsErr ? laid.Error.Message : "");
            using var page = laid.Value;
            return page.Document.GetElementById("out")!.TextContent;
        }
        finally
        {
            File.Delete(fixture);
        }
    }
}
