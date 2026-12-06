// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests.Csp;

/// <summary>
/// HTML "fetch a single module script" for JSON and CSS modules: the request
/// destination follows the module type, and the response's MIME type must fit it.
/// </summary>
[TestClass]
public sealed class ModuleTypeFetchTests
{
    private const string FetchSingle = "https://html.spec.whatwg.org/multipage/webappapis.html#fetch-a-single-module-script";

    private static readonly RenderOptions Options = new(new ViewportSize(800, 600), 16f);

    [SpecFact]
    [Spec("html", FetchSingle, "8.1.4.2")]
    public async Task A_json_module_needs_a_json_mime_type_and_follows_redirects()
    {
        await using var page = CspTestServer.Start();
        page.Serve("/good.json", new CspTestServer.Route("application/json", """{"v":"good"}"""));
        page.Serve("/vendor.json", new CspTestServer.Route("application/vnd.test+json", """{"v":"vendor"}"""));
        page.Serve("/plain.json", new CspTestServer.Route("text/plain", """{"v":"plain"}"""));
        page.Redirect("/moved.json", "/good.json");
        page.Page("/", """
            <!doctype html><body>
            <script type=module>
            for (const name of ['good', 'vendor', 'plain', 'moved']) {
                import('/' + name + '.json', { with: { type: 'json' } }).then(
                    m => { document.body.dataset[name] = m.default.v; },
                    e => { document.body.dataset[name] = e.name; });
            }
            </script>
            """);

        using var laidOut = await LoadAsync(page.Origin + "/");

        var body = laidOut.Document.Body!;
        body.GetAttribute("data-good").Should().Be("good");
        body.GetAttribute("data-vendor").Should().Be("vendor");
        body.GetAttribute("data-plain").Should().Be("TypeError");
        body.GetAttribute("data-moved").Should().Be("good");
    }

    [SpecFact]
    [Spec("html", FetchSingle, "8.1.4.2")]
    public async Task A_css_module_obeys_style_src_and_needs_the_css_mime_type()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        page.Serve("/good.css", new CspTestServer.Route("text/css", "p { color: red; }"));
        page.Serve("/plain.css", new CspTestServer.Route("text/plain", "p { color: red; }"));
        other.Serve("/far.css", new CspTestServer.Route("text/css", "p { color: red; }")
        {
            Headers = [("Access-Control-Allow-Origin", "*")],
        });
        page.Page("/", $$"""
            <!doctype html><body>
            <script type=module>
            const urls = { good: '/good.css', plain: '/plain.css', far: '{{other.Origin}}/far.css' };
            for (const [name, url] of Object.entries(urls)) {
                import(url, { with: { type: 'css' } }).then(
                    m => { document.body.dataset[name] = m.default.cssRules.length; },
                    e => { document.body.dataset[name] = e.name; });
            }
            </script>
            """,
            ("Content-Security-Policy", $"script-src 'self' 'unsafe-inline' {other.Origin}; style-src 'self'"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        var body = laidOut.Document.Body!;
        body.GetAttribute("data-good").Should().Be("1");
        body.GetAttribute("data-plain").Should().Be("TypeError");
        body.GetAttribute("data-far").Should().Be("TypeError");
        other.Hits("/far.css").Should().Be(0);
    }

    private static async Task<LaidOutPage> LoadAsync(string url)
    {
        var result = await new StarlingEngine().LayoutPageAsync(url, Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        return result.Value;
    }
}
