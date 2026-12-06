// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// <c>CSS.registerProperty</c> registers into the document's registry, which
/// the cascade reads alongside <c>@property</c> rules.
/// </summary>
[TestClass]
[Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/")]
public sealed class RegisteredPropertyTests
{
    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#the-registerproperty-function", section: "3.1")]
    [SpecFact]
    public async Task A_script_registration_gives_the_initial_value_and_stops_inheritance()
    {
        var result = await RunAsync(
            "#parent { --x: 10px }",
            """
            CSS.registerProperty({ name: '--x', syntax: '<length>', inherits: false, initialValue: '5px' });
            out = getComputedStyle(document.getElementById('child')).getPropertyValue('--x');
            """);

        result.Should().Be("5px");
    }

    [Spec("css-properties-values-api-1", "https://www.w3.org/TR/css-properties-values-api-1/#the-registerproperty-function", section: "3.1")]
    [SpecFact]
    public async Task A_script_registration_wins_over_an_at_property_rule()
    {
        var result = await RunAsync(
            "@property --y { syntax: '<length>'; inherits: true; initial-value: 1px } #parent { --y: 10px }",
            """
            CSS.registerProperty({ name: '--y', syntax: '<color>', inherits: false, initialValue: 'red' });
            var parent = getComputedStyle(document.getElementById('parent')).getPropertyValue('--y');
            var other = getComputedStyle(document.getElementById('other')).getPropertyValue('--y');
            out = parent === other ? 'initial' : parent;
            """);

        result.Should().Be("initial");
    }

    private static async Task<string> RunAsync(string css, string script)
    {
        var html = $$"""
            <!doctype html><html><head><style>{{css}}</style></head>
            <body><div id="parent"><div id="child"></div></div><div id="other"></div><p id="out">?</p>
            <script>
                var out;
                try { {{script}} } catch (e) { out = 'threw ' + e.name; }
                document.getElementById('out').textContent = out;
            </script></body></html>
            """;
        var engine = new StarlingEngine();
        var fixture = Path.Combine(Path.GetTempPath(), $"starling-registered-{Guid.NewGuid():N}.html");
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
