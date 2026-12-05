// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class FrameSandboxTests
{
    private const string Sandboxing = "https://html.spec.whatwg.org/multipage/browsers.html#sandboxing";
    private const string SandboxAttribute = "https://html.spec.whatwg.org/multipage/iframe-embed-object.html#attr-iframe-sandbox";

    private const string Probe = """
        function probe(fn) { try { var v = fn(); return v === null ? 'null' : String(v); } catch (e) { return e.name; } }
        """;

    [SpecFact]
    [Spec("html", Sandboxing, "7.1.5")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#dom-document-domain", "7.1.1.2")]
    public async Task A_frame_without_allow_scripts_runs_no_script_and_any_sandbox_locks_document_domain()
    {
        await using var server = await LocalServer.Start(ctx => WriteHtml(ctx,
            "<script>document.documentElement.setAttribute('data-r', 'ran');</script>"));
        using var page = new LoopbackPage(server.BaseUrl + "/");
        var frame = LoadFrame(page, "allow-same-origin", server.BaseUrl + "/child.html", """
            var d = frame.contentDocument;
            log([
                probe(function () { return d !== null; }),
                probe(function () { return d.documentElement.getAttribute('data-r'); }),
                probe(function () { return frame.contentWindow.origin === self.origin; }),
                probe(function () { d.domain = d.domain; return 'set'; }),
                probe(function () { document.domain = document.domain; return 'set'; }),
            ].join());
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("true,null,true,SecurityError,set");
        ChildResult(frame).Should().BeNull();
    }

    [SpecFact]
    [Spec("html", Sandboxing, "7.1.5")]
    public async Task A_frame_without_allow_same_origin_runs_script_in_an_opaque_origin()
    {
        await using var server = await LocalServer.Start(ctx => WriteHtml(ctx, $$"""
            <script>{{Probe}}
            document.documentElement.setAttribute('data-r', [self.origin, probe(function () { return parent.document; })].join());
            </script>
            """));
        using var page = new LoopbackPage(server.BaseUrl + "/");
        var frame = LoadFrame(page, "allow-scripts", server.BaseUrl + "/child.html", """
            log([probe(function () { return frame.contentDocument; }), probe(function () { return frame.contentWindow.document; })].join());
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("null,SecurityError");
        ChildResult(frame).Should().Be("null,SecurityError");
    }

    [SpecFact]
    [Spec("html", SandboxAttribute, "4.8.5")]
    public void The_sandbox_token_list_reflects_the_attribute_and_supports_enforced_keywords()
    {
        using var page = new LoopbackPage("http://127.0.0.1/");
        page.Run("""
            var f = document.createElement('iframe');
            f.sandbox.add('allow-scripts', 'allow-forms');
            f.sandbox.remove('allow-forms');
            log([f.getAttribute('sandbox'), f.sandbox.length, f.sandbox.supports('ALLOW-SAME-ORIGIN'),
                f.sandbox.supports('allow-top-navigation-by-user-activation'), f.sandbox.supports('allow-popups'),
                f.sandbox.supports('allow-modals'), f.sandbox.supports('allow-downloads')].join());
            """);

        page.Log.Should().Equal("allow-scripts,1,true,true,false,false,false");
    }

    private static Element LoadFrame(LoopbackPage page, string sandbox, string src, string onLoad)
    {
        page.Run($$"""
            {{Probe}}
            var frame = document.createElement('iframe');
            frame.setAttribute('sandbox', {{System.Text.Json.JsonSerializer.Serialize(sandbox)}});
            document.body.appendChild(frame);
            frame.onload = function () { {{onLoad}} };
            frame.src = {{System.Text.Json.JsonSerializer.Serialize(src)}};
            """);
        return page.Document.GetElementsByTagName("iframe").Single();
    }

    private static string? ChildResult(Element frame) =>
        IFrameBinding.TryGetContext(frame)?.Document.DocumentElement?.GetAttribute("data-r");

    private static void WriteHtml(System.Net.HttpListenerContext ctx, string body)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("<!doctype html><html><head></head><body>" + body + "</body></html>");
        ctx.Response.ContentType = "text/html";
        ctx.Response.OutputStream.Write(bytes);
    }
}
