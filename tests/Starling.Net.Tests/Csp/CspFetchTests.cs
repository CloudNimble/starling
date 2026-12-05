// SPDX-License-Identifier: Apache-2.0
using System.Net;
using AwesomeAssertions;
using Starling.Net.Csp;
using Starling.Net.Fetch;
using Starling.Net.Tests.Fetch;
using Starling.Spec;
using Origin = global::Starling.Url.Origin;
using UrlParser = global::Starling.Url.UrlParser;

namespace Starling.Net.Tests.Csp;

/// <summary>The CSP request check inside <see cref="StarlingHttpClient.FetchAsync"/>.</summary>
[TestClass]
public sealed class CspFetchTests
{
    private const string Spec = "csp3";
    private const string Blocked = "https://w3c.github.io/webappsec-csp/#should-block-request";
    private const string BlockedSection = "4.1.2 Should request be blocked by Content Security Policy?";

    [SpecFact]
    [Spec(Spec, Blocked, BlockedSection)]
    public async Task A_blocked_request_never_reaches_the_server_and_is_reported()
    {
        await using var page = FetchServer.Start(ctx => Write(ctx, "page"));
        await using var other = FetchServer.Start(ctx => Write(ctx, "secret"));
        var csp = Policy(page.Origin, "connect-src 'self'");
        var violations = new List<CspViolation>();
        csp.RequestViolationSink = violations.Add;
        using var client = new StarlingHttpClient();

        var result = await client.FetchAsync(FetchAlgorithmTests.Request(other.Origin + "/x#frag", page.Origin, csp), CancellationToken.None);

        result.IsErr.Should().BeTrue();
        result.Error.Kind.Should().Be(FetchFailureKind.Blocked);
        other.Requests.Should().BeEmpty();
        violations.Should().ContainSingle();
        violations[0].EffectiveDirective.Should().Be("connect-src");
        violations[0].Resource.BlockedUri.Should().Be(other.Origin + "/x");
    }

    [SpecFact]
    [Spec(Spec, Blocked, BlockedSection)]
    public async Task A_redirect_to_a_disallowed_origin_is_blocked_before_the_second_hop()
    {
        await using var other = FetchServer.Start(ctx => Write(ctx, "secret"));
        await using var page = FetchServer.Start(ctx =>
        {
            ctx.Response.StatusCode = 302;
            ctx.Response.Headers["Location"] = other.Origin + "/stolen";
        });
        var csp = Policy(page.Origin, "default-src 'self'");
        using var client = new StarlingHttpClient();

        var result = await client.FetchAsync(FetchAlgorithmTests.Request(page.Origin + "/redirect", page.Origin, csp), CancellationToken.None);

        result.IsErr.Should().BeTrue();
        page.Requests.Should().ContainSingle();
        other.Requests.Should().BeEmpty();
    }

    [SpecFact]
    [Spec(Spec, Blocked, BlockedSection)]
    public async Task A_report_only_policy_reports_but_does_not_block()
    {
        await using var page = FetchServer.Start(ctx => Write(ctx, "page"));
        await using var other = FetchServer.Start(ctx =>
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            Write(ctx, "ok");
        });
        var url = UrlParser.Parse(page.Origin).Value;
        var csp = new CspList(CspSelfOrigin.Of(Origin.Of(url), url),
            [ContentSecurityPolicy.Parse("connect-src 'none'", CspDisposition.Report, CspSource.Header)]);
        var violations = new List<CspViolation>();
        csp.RequestViolationSink = violations.Add;
        using var client = new StarlingHttpClient();

        var result = await client.FetchAsync(FetchAlgorithmTests.Request(other.Origin + "/", page.Origin, csp), CancellationToken.None);

        result.IsOk.Should().BeTrue();
        other.Requests.Should().ContainSingle();
        violations.Should().ContainSingle().Which.Policy.Disposition.Should().Be(CspDisposition.Report);
    }

    private static CspList Policy(string origin, string policy)
    {
        var url = UrlParser.Parse(origin).Value;
        return new CspList(CspSelfOrigin.Of(Origin.Of(url), url),
            [ContentSecurityPolicy.Parse(policy, CspDisposition.Enforce, CspSource.Header)]);
    }

    private static void Write(HttpListenerContext ctx, string body)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
        ctx.Response.OutputStream.Write(bytes);
    }
}
