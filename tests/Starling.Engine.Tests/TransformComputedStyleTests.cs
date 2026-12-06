// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// <c>getComputedStyle</c> for the transform properties: <c>transform</c>
/// resolves to <c>matrix()</c> or <c>matrix3d()</c> against the box, and the
/// individual transform properties serialise their computed values.
/// </summary>
[TestClass]
[Spec("css-transforms-2", "https://www.w3.org/TR/css-transforms-2/")]
public sealed class TransformComputedStyleTests
{
    [Spec("css-transforms-1", "https://www.w3.org/TR/css-transforms-1/#serialization-of-the-computed-value")]
    [SpecFact]
    [DataRow("none", "none")]
    [DataRow("translate(10px, 20px) scale(2)", "matrix(2, 0, 0, 2, 10, 20)")]
    [DataRow("translate(50%, 1em)", "matrix(1, 0, 0, 1, 50, 16)")]
    [DataRow("translateZ(5px)", "matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 5, 1)")]
    [DataRow("translate3d(10px, 0, 0)", "matrix(1, 0, 0, 1, 10, 0)")]
    [DataRow("scale3d(2, 2, 2)", "matrix3d(2, 0, 0, 0, 0, 2, 0, 0, 0, 0, 2, 0, 0, 0, 0, 1)")]
    public async Task Transform_resolves_to_a_matrix(string specified, string expected) =>
        (await ComputedAsync("transform", $"transform: {specified}")).Should().Be(expected);

    [Spec("css-transforms-1", "https://www.w3.org/TR/css-transforms-1/#transform-property")]
    [SpecFact]
    public async Task An_invalid_transform_declaration_is_dropped() =>
        (await ComputedAsync("transform", "transform: translateX(5px); transform: rotate(10px)"))
            .Should().Be("matrix(1, 0, 0, 1, 5, 0)");

    [Spec("css-transforms-2", "https://www.w3.org/TR/css-transforms-2/#individual-transforms")]
    [SpecFact]
    [DataRow("translate", "none", "none")]
    [DataRow("translate", "10px 0", "10px")]
    [DataRow("translate", "10px 20% 0px", "10px 20%")]
    [DataRow("translate", "1em 0 3px", "16px 0px 3px")]
    [DataRow("scale", "2 2", "2")]
    [DataRow("scale", "2 3", "2 3")]
    [DataRow("scale", "50%", "0.5")]
    [DataRow("scale", "1 2 3", "1 2 3")]
    [DataRow("rotate", "z 45deg", "45deg")]
    [DataRow("rotate", "x 90deg", "x 90deg")]
    [DataRow("rotate", "0 0 2 1turn", "360deg")]
    [DataRow("rotate", "1 2 3 10deg", "1 2 3 10deg")]
    [DataRow("perspective", "2em", "32px")]
    public async Task Individual_transform_properties_serialise_their_computed_value(string property, string specified, string expected) =>
        (await ComputedAsync(property, $"{property}: {specified}")).Should().Be(expected);

    private static async Task<string> ComputedAsync(string property, string declarations)
    {
        var html = $$"""
            <!doctype html><html><head><style>body { margin: 0 } #box { width: 100px; height: 50px }</style></head>
            <body><div id="box" style="{{declarations}}"></div><p id="out">?</p>
            <script>
                document.getElementById('out').textContent = getComputedStyle(document.getElementById('box')).getPropertyValue('{{property}}');
            </script></body></html>
            """;
        var engine = new StarlingEngine();
        var fixture = Path.Combine(Path.GetTempPath(), $"starling-transform-{Guid.NewGuid():N}.html");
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
