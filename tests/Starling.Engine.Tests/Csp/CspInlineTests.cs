// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests.Csp;

/// <summary>A page's policy decides which inline scripts, event handlers,
/// javascript: URLs, string compilations and inline styles take effect.</summary>
[TestClass]
public sealed class CspInlineTests
{
    private const string InlineUrl = "https://w3c.github.io/webappsec-csp/#should-block-inline";
    private const string InlineSection = "4.2.3 Should element's inline type behavior be blocked by Content Security Policy?";
    private const string EvalUrl = "https://w3c.github.io/webappsec-csp/#can-compile-strings";
    private const string EvalSection = "4.4.1 EnsureCSPDoesNotBlockStringCompilation";
    private const string NonceUrl = "https://html.spec.whatwg.org/multipage/urls-and-fetching.html#nonce-attributes";
    private const string NonceSection = "2.6.4 Nonce attributes";

    private static readonly RenderOptions Options = new(new ViewportSize(800, 600), 16f);

    [SpecFact]
    [Spec("csp3", InlineUrl, InlineSection)]
    public async Task Only_inline_scripts_with_a_matching_nonce_or_hash_run()
    {
        var body = await RunAsync(
            "script-src 'nonce-abc' 'sha256-9vvswOwAi3UPS9iXcEJd91stR8hdXsrw1o6DlZkk31A=' 'unsafe-inline'",
            """
            <script>document.body.dataset.plain='1';</script>
            <script nonce=abc>document.body.dataset.nonced='1';</script>
            <script nonce=wrong>document.body.dataset.wrong='1';</script>
            <script>document.body.dataset.hashed='1';</script>
            """);

        body.Should().Equal(("hashed", "1"), ("nonced", "1"));
    }

    [SpecFact]
    [Spec("csp3", InlineUrl, InlineSection)]
    public async Task Event_handler_attributes_and_javascript_urls_need_unsafe_inline_or_an_allowed_hash()
    {
        var body = await RunAsync(
            "script-src 'nonce-abc' 'unsafe-hashes' 'sha256-RNJ/+tDsdL1b6aK/azmwcIRI02YElNOCNR40CGWZRkc='",
            """
            <div id=a onclick="document.body.dataset.blocked='1'"></div>
            <div id=b onclick="document.body.dataset.handler='1'"></div>
            <script nonce=abc>
            document.getElementById('a').click();
            document.getElementById('b').click();
            location.href = "javascript:document.body.dataset.js='1'";
            </script>
            """);

        body.Should().Equal(("handler", "1"));
    }

    [SpecFact]
    [Spec("csp3", EvalUrl, EvalSection)]
    public async Task Eval_function_and_string_timers_are_blocked_without_unsafe_eval()
    {
        const string Script = """
            <script nonce=abc>
            var out = [];
            try { eval('1'); out.push('eval'); } catch (e) { out.push(e.name); }
            try { new Function('return 1')(); out.push('function'); } catch (e) { out.push(e.name); }
            try { (0, eval)('1'); out.push('indirect'); } catch (e) { out.push(e.name); }
            out.push(eval({ notString: 1 }).notString);
            setTimeout("document.body.dataset.timer='1'", 0);
            WebAssembly.compile(new Uint8Array([0, 97, 115, 109, 1, 0, 0, 0])).then(() => 'wasm', e => e.name)
              .then(w => document.body.dataset.out = out.join(',') + ',' + w);
            </script>
            """;

        var strict = await RunAsync("script-src 'nonce-abc'", Script);
        var open = await RunAsync("script-src 'nonce-abc' 'unsafe-eval'", Script);

        strict.Should().Equal(("out", "EvalError,EvalError,EvalError,1,CompileError"));
        open.Should().Equal(("out", "eval,function,indirect,1,wasm"), ("timer", "1"));
    }

    [SpecFact]
    [Spec("csp3", InlineUrl, InlineSection)]
    public async Task Style_src_blocks_inline_styles_but_not_cssom_edits()
    {
        var body = await RunAsync(
            "style-src 'self'; script-src 'nonce-abc'",
            """
            <style>#a { color: rgb(255, 0, 0) }</style>
            <div id=a style="background-color: rgb(0, 0, 255)">a</div>
            <div id=b>b</div>
            <script nonce=abc>
            var b = document.getElementById('b');
            b.style.color = 'rgb(0, 128, 0)';
            var a = getComputedStyle(document.getElementById('a'));
            document.body.dataset.out = [document.querySelector('style').sheet === null, a.color, a.backgroundColor, getComputedStyle(b).color].join('|');
            </script>
            """);

        body.Should().Equal(("out", "true|rgb(0, 0, 0)|rgba(0, 0, 0, 0)|rgb(0, 128, 0)"));
    }

    [SpecFact]
    [Spec("html", NonceUrl, NonceSection)]
    public async Task A_header_policy_hides_nonce_attributes_from_the_dom()
    {
        var body = await RunAsync(
            "script-src 'nonce-abc'",
            """
            <script nonce=abc>
            var s = document.currentScript;
            document.body.dataset.out = JSON.stringify([s.getAttribute('nonce'), s.nonce]);
            </script>
            """);

        body.Should().Equal(("out", "[\"\",\"abc\"]"));
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#strict-dynamic-usage", "8.2 Usage of \"'strict-dynamic'\"")]
    public async Task Strict_dynamic_trusts_scripts_a_nonced_script_inserts_and_not_parser_inserted_ones()
    {
        await using var other = CspTestServer.Start();
        other.Serve("/dyn.js", new CspTestServer.Route("text/javascript", "document.body.dataset.dyn = '1';"));
        other.Serve("/parsed.js", new CspTestServer.Route("text/javascript", "document.body.dataset.parsed = '1';"));

        var body = await RunAsync(
            "script-src 'nonce-abc' 'strict-dynamic' 'unsafe-inline' https:",
            $$"""
            <script src="{{other.Origin}}/parsed.js"></script>
            <script>document.body.dataset.inline = '1';</script>
            <script nonce=abc>
            var s = document.createElement('script');
            s.src = '{{other.Origin}}/dyn.js';
            document.body.appendChild(s);
            </script>
            """);

        body.Should().Equal(("dyn", "1"));
        other.Hits("/parsed.js").Should().Be(0);
    }

    [SpecFact]
    [Spec("csp3", "https://w3c.github.io/webappsec-csp/#should-block-inline", "4.2.3 Should element's inline type behavior be blocked by Content Security Policy?")]
    public async Task One_page_style_policy_leaves_a_page_without_a_policy_alone()
    {
        const string Probe = "<style>p { color: red }</style><p style='color: blue'>x</p><script>document.body.dataset.sheet = document.querySelector('style').sheet !== null;</script>";

        var strict = await RunAsync("style-src 'none'", Probe);
        await using var server = CspTestServer.Start();
        server.Page("/", "<!doctype html><head></head><body>" + Probe);
        var result = await new StarlingEngine().LayoutPageAsync(server.Origin + "/", Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        using var open = result.Value;

        strict.Should().Equal(("sheet", "false"));
        open.Document.Body!.GetAttribute("data-sheet").Should().Be("true");
    }

    // Loads the page under the header policy and returns the body's data attributes in name order.
    private static async Task<(string Name, string Value)[]> RunAsync(string policy, string bodyHtml)
    {
        await using var server = CspTestServer.Start();
        server.Page("/", "<!doctype html><head></head><body>" + bodyHtml, ("Content-Security-Policy", policy));
        var result = await new StarlingEngine().LayoutPageAsync(server.Origin + "/", Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        using var page = result.Value;
        return page.Document.Body!.Attributes
            .Where(a => a.Name.StartsWith("data-", StringComparison.Ordinal))
            .Select(a => (a.Name["data-".Length..], a.Value))
            .OrderBy(a => a.Item1, StringComparer.Ordinal)
            .ToArray();
    }
}
