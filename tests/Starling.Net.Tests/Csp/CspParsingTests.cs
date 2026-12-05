// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AwesomeAssertions;
using Starling.Net.Csp;
using Starling.Net.Http;
using Starling.Spec;
using Origin = global::Starling.Url.Origin;
using UrlParser = global::Starling.Url.UrlParser;

namespace Starling.Net.Tests.Csp;

[TestClass]
public sealed class CspParsingTests
{
    private const string Spec = "csp3";
    private const string ParseUrl = "https://w3c.github.io/webappsec-csp/#parse-serialized-policy";
    private const string ParseSection = "2.2.1 Parse a serialized CSP";
    private const string ResponseUrl = "https://w3c.github.io/webappsec-csp/#parse-response-csp";
    private const string ResponseSection = "2.2.2 Parse response's Content Security Policies";
    private const string MatchUrl = "https://w3c.github.io/webappsec-csp/#match-url-to-source-expression";
    private const string MatchSection = "6.7.2.8 Does url match expression in origin with redirect count?";
    private const string InlineUrl = "https://w3c.github.io/webappsec-csp/#match-element-to-source-list";
    private const string InlineSection = "6.7.3.3 Does element match source list for type and source?";
    private const string EvalUrl = "https://w3c.github.io/webappsec-csp/#can-compile-strings";
    private const string EvalSection = "4.4.1 EnsureCSPDoesNotBlockStringCompilation";

    [SpecFact]
    [Spec(Spec, ParseUrl, ParseSection)]
    public void Directive_names_ignore_case_and_the_first_duplicate_wins()
    {
        var policy = ContentSecurityPolicy.Parse("SCRIPT-src 'none'; script-src *; img-src https:", CspDisposition.Enforce, CspSource.Header);

        policy.SourceListOf(CspDirective.ScriptSrc)!.IsNone.Should().BeTrue();
        policy.SourceListOf(CspDirective.ImgSrc)!.Expressions.Should().Equal(new SourceExpression.SchemeSource("https"));
    }

    [SpecFact]
    [Spec(Spec, ParseUrl, ParseSection)]
    public void Unknown_directives_and_non_ascii_tokens_are_ignored()
    {
        var policy = ContentSecurityPolicy.Parse("made-up-src *; img-src ü.example; font-src 'self'", CspDisposition.Enforce, CspSource.Header);

        policy.SourceListOf(CspDirective.ImgSrc).Should().BeNull();
        policy.SourceListOf(CspDirective.FontSrc)!.Has(CspKeyword.Self).Should().BeTrue();
        ContentSecurityPolicy.Parse("made-up-src *", CspDisposition.Enforce, CspSource.Header).IsEmpty.Should().BeTrue();
    }

    [SpecFact]
    [Spec(Spec, ParseUrl, ParseSection)]
    public void Source_expressions_parse_into_their_kinds_and_invalid_tokens_are_dropped()
    {
        var list = ContentSecurityPolicy.Parse(
            "script-src * 'SELF' https: *.example.com:* http://a.example:8080/p/ 'nonce-abc=' 'sha384-q_w-' 'strict-dynamic' 'bogus' a..b http://x:99999 'nonce-a!'",
            CspDisposition.Enforce, CspSource.Header).SourceListOf(CspDirective.ScriptSrc)!;

        list.Expressions.Should().Equal(
            new SourceExpression.Wildcard(),
            new SourceExpression.Keyword(CspKeyword.Self),
            new SourceExpression.SchemeSource("https"),
            new SourceExpression.HostSource(null, new HostPattern.Subdomains(".example.com"), new PortPattern.AnyPort(), null),
            new SourceExpression.HostSource("http", new HostPattern.Exact("a.example"), new PortPattern.Number(8080), "/p/"),
            new SourceExpression.Nonce("abc="),
            new SourceExpression.Hash(CspHashAlgorithm.Sha384, "q/w+"),
            new SourceExpression.Keyword(CspKeyword.StrictDynamic));
    }

    [SpecFact]
    [Spec(Spec, ResponseUrl, ResponseSection)]
    public void Each_header_and_each_comma_separated_policy_is_its_own_policy()
    {
        var headers = new HttpHeaders();
        headers.Add("Content-Security-Policy", "img-src 'none', script-src 'self'");
        headers.Add("Content-Security-Policy", "font-src 'none'");
        headers.Add("Content-Security-Policy", "made-up 1");
        headers.Add("Content-Security-Policy-Report-Only", "connect-src 'none'");

        var list = CspList.FromResponse(headers, Self("https://site.example/"));

        list.Policies.Select(p => (p.Serialized, p.Disposition)).Should().Equal(
            ("img-src 'none'", CspDisposition.Enforce),
            ("script-src 'self'", CspDisposition.Enforce),
            ("font-src 'none'", CspDisposition.Enforce),
            ("connect-src 'none'", CspDisposition.Report));
    }

    [SpecFact]
    [Spec(Spec, "https://html.spec.whatwg.org/multipage/semantics.html#attr-meta-http-equiv-content-security-policy", "Content security policy state")]
    public void A_meta_policy_drops_frame_ancestors()
    {
        var policy = ContentSecurityPolicy.Parse("frame-ancestors 'none'; img-src 'none'", CspDisposition.Enforce, CspSource.Meta);

        policy.SourceListOf(CspDirective.FrameAncestors).Should().BeNull();
        policy.SourceListOf(CspDirective.ImgSrc).Should().NotBeNull();
        ContentSecurityPolicy.Parse("frame-ancestors 'none'", CspDisposition.Enforce, CspSource.Meta).IsEmpty.Should().BeTrue();
    }

    [SpecFact]
    [Spec(Spec, "https://w3c.github.io/webappsec-csp/#directive-sandbox", "6.3.2 sandbox")]
    public void A_header_policy_keeps_sandbox_and_a_meta_policy_drops_it()
    {
        ContentSecurityPolicy.Parse("SANDBOX  allow-scripts ; img-src 'none'", CspDisposition.Enforce, CspSource.Header).Sandbox.Should().Be("allow-scripts");
        ContentSecurityPolicy.Parse("sandbox", CspDisposition.Enforce, CspSource.Header).Sandbox.Should().Be("");
        ContentSecurityPolicy.Parse("sandbox allow-scripts", CspDisposition.Enforce, CspSource.Meta).IsEmpty.Should().BeTrue();
    }

    [SpecFact]
    [Spec(Spec, ParseUrl, ParseSection)]
    public void A_huge_hostile_header_parses_in_linear_time_with_a_bounded_token_count()
    {
        var manyTokens = "script-src 'unsafe-inline' " + string.Concat(Enumerable.Repeat("https://a.example ", 200_000)) + "'nonce-x'";
        var manySemicolons = new string(';', 2_000_000) + "img-src 'none'";
        var manyDirectives = string.Concat(Enumerable.Repeat("x-y-z a;", 200_000)) + "font-src 'none'";

        var watch = Stopwatch.StartNew();
        var tokens = ContentSecurityPolicy.Parse(manyTokens, CspDisposition.Enforce, CspSource.Header);
        var semicolons = ContentSecurityPolicy.Parse(manySemicolons, CspDisposition.Enforce, CspSource.Header);
        var directives = ContentSecurityPolicy.Parse(manyDirectives, CspDisposition.Enforce, CspSource.Header);
        watch.Stop();

        var overLimit = new CspList(Self("https://site.example/"), [tokens]);
        overLimit.CheckInline(InlineCheckType.Script, new InlineElement(null), "x()").Blocked.Should().BeTrue("a list over the limit allows nothing");
        overLimit.UrlMatches(UrlParser.Parse("https://a.example/").Value, tokens.SourceListOf(CspDirective.ScriptSrc)!, 0).Should().BeFalse();
        semicolons.SourceListOf(CspDirective.ImgSrc)!.IsNone.Should().BeTrue();
        directives.SourceListOf(CspDirective.FontSrc)!.IsNone.Should().BeTrue();
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    [SpecFact]
    [Spec(Spec, MatchUrl, MatchSection)]
    public void Host_sources_follow_scheme_host_port_and_path_rules()
    {
        var list = Csp("img-src example.com *.sub.example https://p.example/dir/ http://exact.example/file.png", "http://example.com/");

        Matches(list, "http://example.com/x").Should().BeTrue();
        Matches(list, "https://example.com/x").Should().BeTrue("a schemeless source upgrades http to https");
        Matches(list, "http://example.com:8080/x").Should().BeFalse("the default port is implied");
        Matches(list, "http://a.b.sub.example/").Should().BeTrue();
        Matches(list, "http://sub.example/").Should().BeFalse();
        Matches(list, "https://p.example/dir/deep/img.png").Should().BeTrue();
        Matches(list, "https://p.example/other").Should().BeFalse();
        Matches(list, "https://p.example/other", redirectCount: 1).Should().BeTrue("paths are ignored after a redirect");
        Matches(list, "http://exact.example/file.png").Should().BeTrue();
        Matches(list, "http://exact.example/file.png/more").Should().BeFalse();
        Matches(list, "http://127.0.0.1/").Should().BeFalse();
    }

    [SpecFact]
    [Spec(Spec, "https://w3c.github.io/webappsec-csp/#match-hosts", "6.7.2.10 host-part matching")]
    public void An_ipv4_host_matches_only_a_source_that_names_the_same_address()
    {
        var list = Csp("img-src http://127.0.0.1:8080 *.0.0.1", "http://site.example/");

        Matches(list, "http://127.0.0.1:8080/x.png").Should().BeTrue();
        Matches(list, "http://127.1:8080/x.png").Should().BeTrue("the URL parser writes the address in dotted-decimal form");
        Matches(list, "http://127.0.0.2:8080/x.png").Should().BeFalse();
        Matches(list, "http://127.0.0.1:8081/x.png").Should().BeFalse();
        Matches(list, "http://10.0.0.1/x.png").Should().BeFalse("a wildcard never matches an address");
    }

    [SpecFact]
    [Spec(Spec, MatchUrl, MatchSection)]
    public void Self_star_and_none_follow_their_rules()
    {
        var self = Csp("img-src 'self'", "http://site.example/");
        Matches(self, "http://site.example/a").Should().BeTrue();
        Matches(self, "https://site.example/a").Should().BeTrue("'self' allows a secure upgrade on the default port");
        Matches(self, "ws://site.example/a").Should().BeTrue();
        Matches(self, "http://site.example:81/a").Should().BeFalse();
        Matches(self, "blob:http://site.example/1").Should().BeFalse();

        var star = Csp("img-src *", "http://site.example/");
        Matches(star, "https://any.example/").Should().BeTrue();
        Matches(star, "data:image/png,").Should().BeFalse("* does not cover data:");

        var none = Csp("img-src 'none'", "http://site.example/");
        Matches(none, "http://site.example/").Should().BeFalse();
        var noneWithHost = Csp("img-src 'none' site.example", "http://site.example/");
        Matches(noneWithHost, "http://site.example/").Should().BeTrue("'none' has no effect beside other expressions");
    }

    [SpecFact]
    [Spec(Spec, InlineUrl, InlineSection)]
    public void Inline_script_needs_unsafe_inline_a_matching_nonce_or_a_matching_hash()
    {
        const string Code = "alert(1)";
        var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(Code)));
        var list = Csp($"script-src 'nonce-n1' 'sha256-{hash}'", "http://site.example/");

        list.CheckInline(InlineCheckType.Script, new InlineElement("n1"), "other()").Blocked.Should().BeFalse();
        list.CheckInline(InlineCheckType.Script, new InlineElement("n2"), "other()").Blocked.Should().BeTrue();
        list.CheckInline(InlineCheckType.Script, new InlineElement(null), Code).Blocked.Should().BeFalse();
        list.CheckInline(InlineCheckType.ScriptAttribute, InlineElement.None, Code).Blocked.Should().BeTrue("hashes need 'unsafe-hashes' for attributes");

        var unsafeInline = Csp("script-src 'unsafe-inline' 'nonce-x'", "http://site.example/");
        unsafeInline.CheckInline(InlineCheckType.Script, new InlineElement(null), "x()").Blocked.Should().BeTrue("a nonce disables 'unsafe-inline'");
        Csp("script-src 'unsafe-inline'", "http://site.example/").CheckInline(InlineCheckType.ScriptAttribute, InlineElement.None, "x()").Blocked.Should().BeFalse();
    }

    [SpecFact]
    [Spec(Spec, InlineUrl, InlineSection)]
    public void Unsafe_hashes_lets_a_hash_allow_an_event_handler_and_report_sample_fills_the_sample()
    {
        const string Handler = "doSomething()";
        var hash = Convert.ToBase64String(SHA512.HashData(Encoding.UTF8.GetBytes(Handler)));
        var list = Csp($"script-src 'unsafe-hashes' 'sha512-{hash}' 'report-sample'", "http://site.example/");

        list.CheckInline(InlineCheckType.ScriptAttribute, InlineElement.None, Handler).Blocked.Should().BeFalse();
        var blocked = list.CheckInline(InlineCheckType.ScriptAttribute, InlineElement.None, new string('x', 100));
        blocked.Blocked.Should().BeTrue();
        blocked.Violations.Single().Sample.Should().Be(new string('x', 40));
        blocked.Violations.Single().EffectiveDirective.Should().Be("script-src-attr");
    }

    [SpecFact]
    [Spec(Spec, InlineUrl, InlineSection)]
    public void Strict_dynamic_trusts_script_inserted_but_not_parser_inserted_scripts()
    {
        var list = Csp("script-src 'strict-dynamic' 'nonce-a' 'unsafe-inline' https:", "http://site.example/");
        var url = UrlParser.Parse("https://cdn.example/a.js").Value;

        list.BlocksRequest(new RequestMetadata(RequestDestination.Script, "", ParserMetadata.NotParserInserted), "", url, url, 0).Should().BeFalse();
        list.BlocksRequest(new RequestMetadata(RequestDestination.Script, "", ParserMetadata.ParserInserted), "", url, url, 0).Should().BeTrue();
        list.CheckInline(InlineCheckType.Script, InlineElement.None, "x()").Blocked.Should().BeTrue("'strict-dynamic' disables 'unsafe-inline'");
        list.CheckInline(InlineCheckType.Script, new InlineElement("a"), "x()").Blocked.Should().BeFalse();
    }

    [SpecFact]
    [Spec(Spec, EvalUrl, EvalSection)]
    public void Eval_needs_unsafe_eval_in_script_src_or_default_src_and_report_only_does_not_block()
    {
        var self = Self("http://site.example/");
        var list = new CspList(self, [
            ContentSecurityPolicy.Parse("default-src 'self'", CspDisposition.Enforce, CspSource.Header),
        ]);
        list.CheckEval("1").Blocked.Should().BeTrue();

        var allowed = new CspList(self, [ContentSecurityPolicy.Parse("default-src 'none'; script-src 'unsafe-eval'", CspDisposition.Enforce, CspSource.Header)]);
        allowed.CheckEval("1").Blocked.Should().BeFalse();

        var reportOnly = new CspList(self, [ContentSecurityPolicy.Parse("script-src 'none'", CspDisposition.Report, CspSource.Header)]);
        var verdict = reportOnly.CheckEval("1");
        verdict.Blocked.Should().BeFalse();
        verdict.Violations.Should().ContainSingle().Which.Resource.BlockedUri.Should().Be("eval");
    }

    private static CspSelfOrigin Self(string url)
    {
        var parsed = UrlParser.Parse(url).Value;
        return CspSelfOrigin.Of(Origin.Of(parsed), parsed);
    }

    private static CspList Csp(string policy, string selfUrl) =>
        new(Self(selfUrl), [ContentSecurityPolicy.Parse(policy, CspDisposition.Enforce, CspSource.Header)]);

    private static bool Matches(CspList list, string url, int redirectCount = 0) =>
        list.UrlMatches(UrlParser.Parse(url).Value, list.Policies[0].SourceListOf(CspDirective.ImgSrc)!, redirectCount);
}
