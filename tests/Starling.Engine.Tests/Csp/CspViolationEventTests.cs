// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests.Csp;

/// <summary>A violation fires securitypolicyviolation at the element when it is connected, else at the document.</summary>
[TestClass]
public sealed class CspViolationEventTests
{
    private static readonly RenderOptions Options = new(new ViewportSize(800, 600), 16f);

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#report-violation", "5.5 Report a violation")]
    public async Task Violations_fire_events_with_the_standard_fields()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Serve("/x.png", new CspTestServer.Route("image/png", "x"));
        page.Page("/", $$"""
            <!doctype html><head><script nonce=abc>
            var seen = [];
            document.addEventListener('securitypolicyviolation', function (e) {
              seen.push([e.target === document ? 'document' : e.target.localName, e.effectiveDirective, e.violatedDirective,
                e.blockedURI, e.sample, e.disposition, e.statusCode, e.bubbles, e.composed, e instanceof SecurityPolicyViolationEvent].join('|'));
              document.documentElement.dataset.seen = seen.sort().join('\n');
            });
            </script></head><body>
            <script>document.body.dataset.ran = 1; // a long inline script that the sample cuts short</script>
            <img src="{{other.Origin}}/x.png#frag">
            <script nonce=abc>try { eval('1 + 1'); } catch (e) {}</script>
            """,
            ("Content-Security-Policy", "script-src 'nonce-abc' 'report-sample'; img-src 'none'"),
            ("Content-Security-Policy-Report-Only", "style-src 'none'"));

        var result = await new StarlingEngine().LayoutPageAsync(page.Origin + "/", Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        using var laidOut = result.Value;

        laidOut.Document.DocumentElement!.GetAttribute("data-seen")!.Split('\n').Should().Equal(
            $"document|img-src|img-src|{other.Origin}/x.png||enforce|200|true|true|true",
            "document|script-src|script-src|eval|1 + 1|enforce|200|true|true|true",
            "script|script-src-elem|script-src-elem|inline|document.body.dataset.ran = 1; // a long|enforce|200|true|true|true");
        laidOut.Document.Body!.GetAttribute("data-ran").Should().BeNull();
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#report-violation", "5.5 Report a violation")]
    public async Task A_report_only_policy_reports_without_blocking()
    {
        await using var page = CspTestServer.Start();
        page.Page("/", """
            <!doctype html><head><script>
            document.addEventListener('securitypolicyviolation', function (e) {
              document.documentElement.dataset.seen = [e.target.localName, e.effectiveDirective, e.disposition].join('|');
            });
            </script><style>p { color: red }</style></head><body><p>x</p>
            <script>document.body.dataset.sheet = document.querySelector('style').sheet !== null;</script>
            """,
            ("Content-Security-Policy-Report-Only", "style-src 'none'"));

        var result = await new StarlingEngine().LayoutPageAsync(page.Origin + "/", Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        using var laidOut = result.Value;

        laidOut.Document.DocumentElement!.GetAttribute("data-seen").Should().Be("style|style-src-elem|report");
        laidOut.Document.Body!.GetAttribute("data-sheet").Should().Be("true");
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#report-violation", "5.5 Report a violation")]
    public async Task Violations_found_before_the_window_exists_are_capped()
    {
        await using var page = CspTestServer.Start();
        var styles = string.Concat(Enumerable.Range(0, 300).Select(i => $"<style>p{{i}} {{ color: red }}</style>"));
        page.Page("/", $$"""
            <!doctype html><head>{{styles}}<script>
            var count = 0;
            document.addEventListener('securitypolicyviolation', function () { document.documentElement.dataset.count = ++count; });
            </script></head><body>
            """,
            ("Content-Security-Policy-Report-Only", "style-src 'none'"));

        var result = await new StarlingEngine().LayoutPageAsync(page.Origin + "/", Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        using var laidOut = result.Value;

        laidOut.Document.DocumentElement!.GetAttribute("data-count").Should().Be("256");
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#report-violation", "5.5 Report a violation")]
    public async Task A_frame_with_its_own_policy_reports_its_blocked_loads_and_meta_violations()
    {
        await using var page = CspTestServer.Start();
        page.Page("/frame", """
            <!doctype html><head><script>
            var seen = [];
            document.addEventListener('securitypolicyviolation', function (e) {
              seen.push(e.effectiveDirective);
              parent.document.body.dataset.seen = seen.sort().join(',');
            });
            </script></head><body><script>
            fetch('/y').catch(function () {});
            var meta = document.createElement('meta');
            meta.httpEquiv = 'Content-Security-Policy';
            meta.content = "style-src 'none'";
            document.head.appendChild(meta);
            var style = document.createElement('style');
            style.textContent = 'p { color: red }';
            document.head.appendChild(style);
            style.sheet;
            </script>
            """,
            ("Content-Security-Policy", "connect-src 'none'"));
        page.Page("/", "<!doctype html><body><iframe src=/frame></iframe><script>1</script>");

        var result = await new StarlingEngine().LayoutPageAsync(page.Origin + "/", Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        using var laidOut = result.Value;

        laidOut.Document.Body!.GetAttribute("data-seen").Should().Be("connect-src,style-src-elem");
        page.Hits("/y").Should().Be(0);
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#report-violation", "5.5 Report a violation")]
    public async Task A_document_reports_a_blocked_url_once_and_at_most_256_blocked_urls()
    {
        await using var page = CspTestServer.Start();
        page.Page("/", """
            <!doctype html><head><script>
            var count = 0;
            document.addEventListener('securitypolicyviolation', function () { document.documentElement.dataset.count = ++count; });
            for (var i = 0; i < 300; i++) { fetch('/a' + i).catch(function () {}); fetch('/a' + i).catch(function () {}); }
            </script></head><body>
            """,
            ("Content-Security-Policy", "connect-src 'none'"));

        var result = await new StarlingEngine().LayoutPageAsync(page.Origin + "/", Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        using var laidOut = result.Value;

        laidOut.Document.DocumentElement!.GetAttribute("data-count").Should().Be("256");
        page.TotalHits.Should().Be(1);
    }
}
