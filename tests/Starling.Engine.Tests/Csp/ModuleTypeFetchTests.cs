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

    [SpecFact]
    [Spec("html", FetchSingle, "8.1.4.2")]
    public async Task A_javascript_module_needs_a_javascript_mime_type_in_pages_and_frames()
    {
        await using var page = CspTestServer.Start();
        page.Serve("/good.js", new CspTestServer.Route("text/javascript", "export const v = 'good';"));
        page.Serve("/plain.js", new CspTestServer.Route("text/plain", "export const v = 'plain';"));
        page.Serve("/frame.html", new CspTestServer.Route("text/html", """
            <!doctype html><body>
            <script type=module src=/plain.js onerror="parent.document.body.dataset.frame = 'error'"></script>
            """));
        page.Page("/", """
            <!doctype html><body>
            <script type=module src=/plain.js onerror="document.body.dataset.parsed = 'error'"></script>
            <script type=module>
            for (const name of ['good', 'plain']) {
                import('/' + name + '.js').then(m => { document.body.dataset[name] = m.v; }, e => { document.body.dataset[name] = e.name; });
            }
            const inserted = document.createElement('script');
            inserted.type = 'module';
            inserted.src = '/plain.js';
            inserted.onerror = () => { document.body.dataset.inserted = 'error'; };
            document.body.append(inserted);
            </script>
            <iframe src=/frame.html></iframe>
            """);

        using var laidOut = await LoadAsync(page.Origin + "/");

        var body = laidOut.Document.Body!;
        body.GetAttribute("data-parsed").Should().Be("error");
        body.GetAttribute("data-good").Should().Be("good");
        body.GetAttribute("data-plain").Should().Be("TypeError");
        body.GetAttribute("data-inserted").Should().Be("error");
        body.GetAttribute("data-frame").Should().Be("error");
    }

    [SpecFact]
    [Spec("fetch", "https://fetch.spec.whatwg.org/#should-response-to-request-be-blocked-due-to-nosniff?", "4.1")]
    public async Task A_classic_script_is_blocked_by_nosniff_or_a_media_mime_type()
    {
        await using var page = CspTestServer.Start();
        page.Serve("/plain.js", new CspTestServer.Route("text/plain", "document.body.dataset.plain = 'ran';"));
        page.Serve("/nosniff.js", new CspTestServer.Route("text/plain", "document.body.dataset.nosniff = 'ran';")
        {
            Headers = [("X-Content-Type-Options", "nosniff")],
        });
        page.Serve("/typed.js", new CspTestServer.Route("text/javascript", "document.body.dataset.typed = 'ran';")
        {
            Headers = [("X-Content-Type-Options", "nosniff")],
        });
        page.Serve("/image.js", new CspTestServer.Route("image/png", "document.body.dataset.image = 'ran';"));
        page.Serve("/csv.js", new CspTestServer.Route("text/csv", "document.body.dataset.csv = 'ran';"));
        page.Serve("/nosniff.css", new CspTestServer.Route("text/plain", "#p { color: rgb(255, 0, 0); }")
        {
            Headers = [("X-Content-Type-Options", "nosniff")],
        });
        page.Page("/", """
            <!doctype html><body>
            <link rel=stylesheet href=/nosniff.css onload="document.body.dataset.sheet = 'load'" onerror="document.body.dataset.sheet = 'error'">
            <script src=/plain.js></script>
            <script src=/nosniff.js onerror="document.body.dataset.nosniff = 'error'"></script>
            <script src=/typed.js></script>
            <script src=/image.js onerror="document.body.dataset.image = 'error'"></script>
            <script>
            const csv = document.createElement('script');
            csv.src = '/csv.js';
            csv.onerror = () => { document.body.dataset.csv = 'error'; };
            document.body.append(csv);
            </script>
            <p id=p>x</p>
            <script>document.body.dataset.color = getComputedStyle(document.getElementById('p')).color;</script>
            """);

        using var laidOut = await LoadAsync(page.Origin + "/");

        var body = laidOut.Document.Body!;
        body.GetAttribute("data-plain").Should().Be("ran");
        body.GetAttribute("data-nosniff").Should().Be("error");
        body.GetAttribute("data-typed").Should().Be("ran");
        body.GetAttribute("data-image").Should().Be("error");
        body.GetAttribute("data-csv").Should().Be("error");
        body.GetAttribute("data-sheet").Should().Be("error");
        body.GetAttribute("data-color").Should().Be("rgb(0, 0, 0)");
    }

    private static async Task<LaidOutPage> LoadAsync(string url)
    {
        var result = await new StarlingEngine().LayoutPageAsync(url, Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        return result.Value;
    }
}
