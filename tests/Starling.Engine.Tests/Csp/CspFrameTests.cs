// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests.Csp;

/// <summary>Each frame document has its own policy container: its response's
/// policies, or a copy of its container's for an about:blank document.</summary>
[TestClass]
public sealed class CspFrameTests
{
    private const string FetchUrl = "https://w3c.github.io/webappsec-csp/#should-block-request";
    private const string FetchSection = "4.1.2 Should request be blocked by Content Security Policy?";
    private const string InheritUrl = "https://html.spec.whatwg.org/multipage/browsers.html#policy-containers";
    private const string InheritSection = "7.1.5 Policy containers";

    private static readonly RenderOptions Options = new(new ViewportSize(800, 600), 16f);

    [SpecFact]
    [Spec("csp3", FetchUrl, FetchSection)]
    public async Task Frame_src_self_keeps_a_frame_from_loading_another_origin()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Page("/frame", "<!doctype html><p>framed");
        page.Page("/", $"<!doctype html><body><iframe src='{other.Origin}/frame'></iframe><script>1</script>",
            ("Content-Security-Policy", "frame-src 'self'"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/frame").Should().Be(0);
    }

    [SpecFact]
    [Spec("csp3", FetchUrl, FetchSection)]
    public async Task Frame_src_blocks_a_frame_redirected_to_another_origin_and_reports_it()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Page("/frame", "<!doctype html>x");
        page.Redirect("/hop", other.Origin + "/frame");
        page.Page("/", """
            <!doctype html><body><script>
            document.addEventListener('securitypolicyviolation', function (e) {
              document.body.dataset.seen = e.effectiveDirective + '|' + e.blockedURI;
            });
            </script><iframe src=/hop></iframe><script>1</script>
            """,
            ("Content-Security-Policy", "frame-src 'self'"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        page.Hits("/hop").Should().Be(1);
        other.Hits("/frame").Should().Be(0);
        // CSP §5.3: the report names the URL the page requested, not the redirect target.
        laidOut.Document.Body!.GetAttribute("data-seen").Should().Be($"frame-src|{page.Origin}/hop");
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#frame-ancestors-navigation-response", "6.4.2.1 frame-ancestors Navigation Response Check")]
    public async Task Frame_ancestors_comes_from_the_response_after_redirects()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Serve("/refused.js", new CspTestServer.Route("text/javascript", "1"));
        other.Serve("/allowed.js", new CspTestServer.Route("text/javascript", "1"));
        other.Page("/refused", "<!doctype html><script src=/refused.js></script>", ("Content-Security-Policy", "frame-ancestors 'none'"));
        other.Page("/allowed", "<!doctype html><script src=/allowed.js></script>");
        other.Redirect("/to-refused", "/refused");
        other.Redirect("/to-allowed", "/allowed", ("Content-Security-Policy", "frame-ancestors 'none'"));
        page.Page("/", $"<!doctype html><body><iframe src='{other.Origin}/to-refused'></iframe><iframe src='{other.Origin}/to-allowed'></iframe><script>1</script>");

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/refused").Should().Be(1);
        other.Hits("/refused.js").Should().Be(0);
        other.Hits("/allowed.js").Should().Be(1);
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#directive-sandbox", "6.3.2 sandbox")]
    public async Task A_frame_response_sandbox_directive_disables_its_scripts()
    {
        await using var page = CspTestServer.Start();
        foreach (var name in new[] { "strict", "scripts", "report" })
        {
            page.Serve($"/{name}.js", new CspTestServer.Route("text/javascript", "1"));
        }

        page.Page("/strict", "<!doctype html><script src=/strict.js></script>", ("Content-Security-Policy", "sandbox"));
        page.Page("/scripts", "<!doctype html><script src=/scripts.js></script>", ("Content-Security-Policy", "sandbox allow-scripts"));
        page.Page("/report", "<!doctype html><script src=/report.js></script>", ("Content-Security-Policy-Report-Only", "sandbox"));
        page.Page("/", "<!doctype html><body><iframe src=/strict></iframe><iframe src=/scripts></iframe><iframe src=/report></iframe><script>1</script>");

        using var laidOut = await LoadAsync(page.Origin + "/");

        page.Hits("/strict").Should().Be(1);
        page.Hits("/strict.js").Should().Be(0);
        page.Hits("/scripts.js").Should().Be(1);
        page.Hits("/report.js").Should().Be(1);
    }

    [SpecFact]
    [Spec("csp3", FetchUrl, FetchSection)]
    public async Task A_frame_response_policy_governs_the_frame_document_loads()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Serve("/evil.js", new CspTestServer.Route("text/javascript", "1"));
        other.Serve("/x.png", new CspTestServer.Route("image/png", "x"));
        page.Page("/frame", $"<!doctype html><body><script src='{other.Origin}/evil.js'></script><img src='{other.Origin}/x.png'>",
            ("Content-Security-Policy", "default-src 'self'"));
        page.Page("/", "<!doctype html><body><iframe src='/frame'></iframe><script>1</script>");

        using var laidOut = await LoadAsync(page.Origin + "/");

        page.Hits("/frame").Should().Be(1);
        other.TotalHits.Should().Be(0);
    }

    [SpecFact]
    [Spec("html", InheritUrl, InheritSection)]
    public async Task An_about_blank_frame_inherits_its_container_policy()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        var html = $"""
            <!doctype html><body><iframe></iframe><script>
            document.querySelector('iframe').contentWindow.fetch('{other.Origin}/data').catch(() => 0);
            </script>
            """;
        page.Page("/", html, ("Content-Security-Policy", "connect-src 'self'"));
        page.Page("/open", html);

        using var control = await LoadAsync(page.Origin + "/open");
        var controlHits = other.TotalHits;
        using var laidOut = await LoadAsync(page.Origin + "/");

        controlHits.Should().Be(1);
        other.TotalHits.Should().Be(controlHits);
    }

    private static async Task<LaidOutPage> LoadAsync(string url)
    {
        var result = await new StarlingEngine().LayoutPageAsync(url, Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        return result.Value;
    }
}
