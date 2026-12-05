// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests.Csp;

/// <summary>A page's Content Security Policy keeps its loads from reaching another origin.</summary>
[TestClass]
public sealed class CspFetchDirectiveTests
{
    private const string Spec = "csp3";
    private const string FetchUrl = "https://w3c.github.io/webappsec-csp/#should-block-request";
    private const string FetchSection = "4.1.2 Should request be blocked by Content Security Policy?";
    private const string MetaUrl = "https://html.spec.whatwg.org/multipage/semantics.html#attr-meta-http-equiv-content-security-policy";
    private const string MetaSection = "Content security policy state";

    private static readonly RenderOptions Options = new(new ViewportSize(800, 600), 16f);

    [SpecFact]
    [Spec(Spec, FetchUrl, FetchSection)]
    public async Task Img_src_self_keeps_an_injected_image_from_another_origin()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        page.Page("/", $"<!doctype html><body><img src='{other.Origin}/beacon.png'><img src='/own.png'>",
            ("Content-Security-Policy", "img-src 'self'"));
        page.Serve("/own.png", new CspTestServer.Route("image/png", "x"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/beacon.png").Should().Be(0);
        page.Hits("/own.png").Should().Be(1);
    }

    [SpecFact]
    [Spec(Spec, FetchUrl, FetchSection)]
    public async Task Script_src_self_keeps_an_injected_external_script_from_loading_or_running()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Serve("/evil.js", new CspTestServer.Route("text/javascript", "document.body.dataset.pwned = 'yes';"));
        page.Page("/", $"<!doctype html><body><script src='{other.Origin}/evil.js'></script>",
            ("Content-Security-Policy", "script-src 'self'"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/evil.js").Should().Be(0);
        laidOut.Document.Body!.GetAttribute("data-pwned").Should().BeNull();
    }

    [SpecFact]
    [Spec(Spec, FetchUrl, FetchSection)]
    public async Task Connect_src_keeps_fetch_and_xhr_from_exfiltrating_to_another_origin()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        page.Page("/", $$"""
            <!doctype html><body><script>
            fetch('{{other.Origin}}/fetch').catch(() => document.body.dataset.fetch = 'blocked');
            var x = new XMLHttpRequest(); x.open('GET', '{{other.Origin}}/xhr'); x.send();
            new EventSource('{{other.Origin}}/sse');
            </script>
            """,
            ("Content-Security-Policy", "connect-src 'self'"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.TotalHits.Should().Be(0);
        laidOut.Document.Body!.GetAttribute("data-fetch").Should().Be("blocked");
    }

    [SpecFact]
    [Spec(Spec, FetchUrl, FetchSection)]
    public async Task Default_src_none_blocks_a_stylesheet_and_a_report_only_policy_blocks_nothing()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Serve("/a.css", new CspTestServer.Route("text/css", "body { color: red }"));
        other.Serve("/b.png", new CspTestServer.Route("image/png", "x"));
        page.Page("/", $"<!doctype html><link rel=stylesheet href='{other.Origin}/a.css'><body><img src='{other.Origin}/b.png'>",
            ("Content-Security-Policy", "default-src 'none'; img-src *"),
            ("Content-Security-Policy-Report-Only", "img-src 'none'"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/a.css").Should().Be(0);
        other.Hits("/b.png").Should().Be(1);
    }

    [SpecFact]
    [Spec(Spec, MetaUrl, MetaSection)]
    public async Task A_meta_policy_governs_only_the_content_after_it()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Serve("/before.css", new CspTestServer.Route("text/css", "p { color: red }"));
        other.Serve("/after.css", new CspTestServer.Route("text/css", "p { color: blue }"));
        page.Page("/", $"""
            <!doctype html><head>
            <link rel=stylesheet href='{other.Origin}/before.css'>
            <meta http-equiv="Content-Security-Policy" content="style-src 'self'; img-src 'none'">
            <link rel=stylesheet href='{other.Origin}/after.css'>
            </head><body><img src='{other.Origin}/late.png'>
            """);

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/before.css").Should().Be(1);
        other.Hits("/after.css").Should().Be(0);
        other.Hits("/late.png").Should().Be(0);
    }

    [SpecFact]
    [Spec(Spec, MetaUrl, MetaSection)]
    public async Task A_meta_policy_outside_head_is_ignored()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        other.Serve("/x.png", new CspTestServer.Route("image/png", "x"));
        page.Page("/", $"""
            <!doctype html><head></head><body>
            <meta http-equiv="Content-Security-Policy" content="img-src 'none'">
            <img src='{other.Origin}/x.png'>
            """);

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/x.png").Should().Be(1);
    }

    [SpecFact]
    [Spec(Spec, FetchUrl, FetchSection)]
    public async Task A_nonced_module_script_imports_under_its_nonce_and_a_bytes_import_obeys_connect_src()
    {
        await using var page = CspTestServer.Start();
        page.Serve("/m.js", new CspTestServer.Route("text/javascript", "import './dep.js'; import('./late.js').catch(() => 0);"));
        page.Serve("/dep.js", new CspTestServer.Route("text/javascript", "document.body.dataset.dep = 'yes';"));
        page.Serve("/b.js", new CspTestServer.Route("text/javascript", "import d from './x.bin' with { type: 'bytes' };"));
        page.Serve("/x.bin", new CspTestServer.Route("application/octet-stream", "x"));
        page.Page("/", """
            <!doctype html><body>
            <script type=module nonce=abc src=/m.js></script>
            <script type=module nonce=abc src=/b.js></script>
            <script type=module src=/dep.js></script>
            """,
            ("Content-Security-Policy", "script-src 'nonce-abc'; connect-src 'none'"));

        using var laidOut = await LoadAsync(page.Origin + "/");

        laidOut.Document.Body!.GetAttribute("data-dep").Should().Be("yes");
        page.Hits("/dep.js").Should().Be(1);
        page.Hits("/x.bin").Should().Be(0);
    }

    [SpecFact]
    [Spec(Spec, FetchUrl, FetchSection)]
    public async Task A_file_page_meta_policy_blocks_fetch_of_a_local_file()
    {
        var dir = Directory.CreateTempSubdirectory("starling-csp-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "data.txt"), "secret");
            var script = """
                <script>
                fetch('data.txt').then(r => r.text()).then(t => document.body.dataset.fetch = t, () => document.body.dataset.fetch = 'blocked');
                </script>
                """;
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "open.html"), "<!doctype html><head></head><body>" + script);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "strict.html"),
                "<!doctype html><head><meta http-equiv=Content-Security-Policy content=\"connect-src 'none'\"></head><body>" + script);

            using var open = await LoadAsync(new Uri(Path.Combine(dir.FullName, "open.html")).AbsoluteUri);
            using var strict = await LoadAsync(new Uri(Path.Combine(dir.FullName, "strict.html")).AbsoluteUri);

            open.Document.Body!.GetAttribute("data-fetch").Should().Be("secret");
            strict.Document.Body!.GetAttribute("data-fetch").Should().Be("blocked");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [SpecFact]
    [Spec(Spec, MetaUrl, MetaSection)]
    public async Task A_meta_policy_script_inserts_into_head_governs_later_loads()
    {
        await using var page = CspTestServer.Start();
        await using var other = CspTestServer.Start();
        page.Page("/", $$"""
            <!doctype html><head></head><body><script>
            fetch('{{other.Origin}}/before').catch(() => 0);
            var meta = document.createElement('meta');
            meta.httpEquiv = 'Content-Security-Policy';
            meta.content = "connect-src 'self'";
            document.head.appendChild(meta);
            fetch('{{other.Origin}}/after').catch(() => document.body.dataset.after = 'blocked');
            </script>
            """);

        using var laidOut = await LoadAsync(page.Origin + "/");

        other.Hits("/before").Should().Be(1);
        other.Hits("/after").Should().Be(0);
        laidOut.Document.Body!.GetAttribute("data-after").Should().Be("blocked");
    }

    private static async Task<LaidOutPage> LoadAsync(string url)
    {
        var result = await new StarlingEngine().LayoutPageAsync(url, Options, CancellationToken.None);
        result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
        return result.Value;
    }
}
