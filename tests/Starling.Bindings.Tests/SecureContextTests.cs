// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// HTML secure contexts: which environments are secure, and the Web IDL
/// <c>[SecureContext]</c> members that only a secure environment exposes.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SecureContextTests
{
    private const string Html = "html";
    private const string SecureContextsUrl = "https://html.spec.whatwg.org/multipage/webappapis.html#secure-contexts";
    private const string SecureContextsSection = "8.1.3.5 Secure contexts";
    private const string WebIdl = "webidl";
    private const string SecureContextAttributeUrl = "https://webidl.spec.whatwg.org/#SecureContext";
    private const string SecureContextAttributeSection = "3.3.19 [SecureContext]";

    private const string SecureSurface = "[isSecureContext, typeof crypto.subtle, typeof crypto.randomUUID, typeof SubtleCrypto, typeof navigator.locks].join('|')";

    [SpecFact]
    [Spec(WebIdl, SecureContextAttributeUrl, SecureContextAttributeSection)]
    [DataRow("https://example.test/", "true|true|true|true|function|function")]
    [DataRow("http://example.test/", "false|false|false|true|function|undefined")]
    public void Crypto_keeps_getRandomValues_and_drops_subtle_and_randomUUID_in_a_non_secure_page(string url, string expected)
    {
        using var page = new LoopbackPage(url);

        page.Run("""
            var proto = Crypto.prototype;
            log([isSecureContext, 'subtle' in proto, 'randomUUID' in proto, 'getRandomValues' in proto,
                typeof crypto.getRandomValues(new Uint8Array(4)).length === 'number' ? 'function' : 'none',
                typeof CryptoKey].join('|'));
            """);

        page.Log.Should().Equal(expected);
    }

    [SpecFact]
    [Spec(Html, SecureContextsUrl, SecureContextsSection)]
    [DataRow("https://example.test/", "true|object|function|function|object")]
    [DataRow("http://example.test/", "false|undefined|undefined|undefined|undefined")]
    public void A_blank_frame_is_secure_only_when_its_parent_is(string parentUrl, string expected)
    {
        using var page = new LoopbackPage(parentUrl);

        page.Run($$"""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            log(frame.contentWindow.eval("{{SecureSurface}}"));
            """);

        page.Log.Should().Equal(expected);
    }

    [SpecFact]
    [Spec(Html, SecureContextsUrl, SecureContextsSection)]
    [DataRow("https://example.test/", "true|object|function|function|object")]
    [DataRow("http://example.test/", "false|undefined|undefined|undefined|undefined")]
    public async Task A_frame_from_a_trustworthy_url_is_secure_only_when_its_parent_is(string parentUrl, string expected)
    {
        await using var child = await LocalServer.Start(ctx => WriteHtml(ctx,
            $"<script>document.documentElement.setAttribute('data-r', {SecureSurface});</script>"));
        using var page = new LoopbackPage(parentUrl);
        page.Run($$"""
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            frame.onload = function () { log('loaded'); };
            frame.src = '{{child.BaseUrl}}/child.html';
            """);

        await page.PumpUntilLogged(1);

        var frame = page.Document.GetElementsByTagName("iframe").Single();
        IFrameBinding.TryGetContext(frame)?.Document.DocumentElement?.GetAttribute("data-r").Should().Be(expected);
    }

    [SpecFact]
    [Spec(Html, SecureContextsUrl, SecureContextsSection)]
    [DataRow("https://example.test/app/", "true|object|function|function|undefined")]
    [DataRow("http://localhost:8080/app/", "true|object|function|function|undefined")]
    [DataRow("http://example.test/app/", "false|undefined|undefined|undefined|undefined")]
    public async Task A_worker_is_secure_only_when_its_creator_is(string pageUrl, string expected)
    {
        // A data: URL is potentially trustworthy, so only the creator decides.
        string source = $"postMessage({SecureSurface});";
        string worker = "'data:text/javascript;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(source)) + "'";
        using var page = new LoopbackPage(pageUrl);
        page.Run($$"""
            var worker = new Worker({{worker}});
            worker.onmessage = function (e) { log(e.data); };
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal(expected);
    }

    private static void WriteHtml(System.Net.HttpListenerContext ctx, string body)
    {
        var bytes = Encoding.UTF8.GetBytes("<!doctype html><html><head></head><body>" + body + "</body></html>");
        ctx.Response.ContentType = "text/html";
        ctx.Response.OutputStream.Write(bytes);
    }
}
