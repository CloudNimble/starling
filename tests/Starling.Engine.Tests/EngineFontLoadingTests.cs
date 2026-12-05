// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Paint;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// CSS Font Loading 3 through the engine: a face that script loads and adds
/// to <c>document.fonts</c> lays out text in its family, and stops once script
/// deletes it. The page measures a run of narrow letters, which the bundled
/// monospace face draws much wider than the default face.
/// </summary>
[TestClass]
public sealed class EngineFontLoadingTests
{
    private static readonly RenderOptions DefaultOptions = new(new ViewportSize(800, 600), 16f);

    private string _directory = "";

    [TestInitialize]
    public void WriteFont()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"starling-font-loading-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        File.WriteAllBytes(Path.Combine(_directory, "mono.ttf"), BundledFontBytes("GeistMono-Variable.ttf"));
    }

    [TestCleanup]
    public void DeleteFont()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [SpecFact]
    [Spec("css-font-loading-3", "https://drafts.csswg.org/css-font-loading/#font-face-set-css", "5")]
    public async Task Script_added_face_changes_layout_until_it_is_deleted()
    {
        var html = """
            <!doctype html><html><body style='margin:0'>
            <p id='out'>?</p>
            <span id='probe' style='display: inline-block; font-family: Probe, sans-serif; font-size: 40px'>iiiiiiiiii</span>
            <script>
                var probe = document.getElementById('probe');
                var width = () => Math.round(probe.getBoundingClientRect().width);
                var before = width();
                var face = new FontFace('Probe', 'url(mono.ttf)');
                face.load().then(() => {
                    var loadedOnly = width();
                    document.fonts.add(face);
                    var added = width();
                    document.fonts.delete(face);
                    var deleted = width();
                    document.getElementById('out').textContent = 'widths ' + [before, loadedOnly, added, deleted].join(' ');
                }, e => { document.getElementById('out').textContent = 'failed ' + e.name; });
            </script>
            </body></html>
            """;

        var outcome = await RenderHtmlAsync(html);

        var widths = System.Text.RegularExpressions.Regex.Match(outcome.DisplayText, @"widths (\d+) (\d+) (\d+) (\d+)");
        widths.Success.Should().BeTrue(outcome.DisplayText);
        var (before, loadedOnly, added, deleted) = (int.Parse(widths.Groups[1].Value), int.Parse(widths.Groups[2].Value),
            int.Parse(widths.Groups[3].Value), int.Parse(widths.Groups[4].Value));
        loadedOnly.Should().Be(before, "a face outside the set does not take part in matching");
        added.Should().BeGreaterThan(before + 50, "monospace letters are wider than proportional ones");
        deleted.Should().Be(before);
    }

    [SpecFact]
    [Spec("css-font-loading-3", "https://drafts.csswg.org/css-font-loading/#font-face-css-connection", "2.3")]
    public async Task Engine_loads_of_font_face_rules_settle_the_connected_faces()
    {
        var html = """
            <!doctype html><html><head><style>
            @font-face { font-family: Probe; src: url(mono.ttf); }
            @font-face { font-family: Missing; src: url(missing.ttf); }
            </style></head><body>
            <p id='out'>?</p>
            <span style='font-family: Probe'>probe</span><span style='font-family: Missing'>missing</span>
            <script>
                var [probe, missing] = [...document.fonts];
                Promise.allSettled([probe.loaded, missing.loaded]).then(results => {
                    document.getElementById('out').textContent = 'settled ' + probe.status + ' ' + missing.status + ' '
                        + results.map(r => r.status + (r.reason ? ':' + r.reason.name : '')).join(' ');
                });
            </script>
            </body></html>
            """;

        var outcome = await RenderHtmlAsync(html);

        outcome.DisplayText.Should().Contain("settled loaded error fulfilled rejected:NetworkError");
    }

    private async Task<RenderOutcome> RenderHtmlAsync(string html)
    {
        var page = Path.Combine(_directory, "page.html");
        var png = Path.Combine(_directory, "page.png");
        await File.WriteAllTextAsync(page, html, CancellationToken.None);
        var result = await new StarlingEngine().RenderAsync(new Uri(page).AbsoluteUri, DefaultOptions, png, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        return result.Value;
    }

    private static byte[] BundledFontBytes(string suffix)
    {
        var assembly = typeof(FontFaceRegistry).Assembly;
        var resource = assembly.GetManifestResourceNames()
            .First(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
