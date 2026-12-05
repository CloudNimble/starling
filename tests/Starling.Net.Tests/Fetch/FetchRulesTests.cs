// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Net.Fetch;
using Starling.Net.Http;
using Starling.Spec;
using UrlParser = global::Starling.Url.UrlParser;

namespace Starling.Net.Tests.Fetch;

[TestClass]
public sealed class FetchRulesTests
{
    private const string Headers = "https://fetch.spec.whatwg.org/#terminology-headers";
    private const string HeadersSection = "Headers";

    [SpecFact]
    [Spec("referrer-policy", "https://w3c.github.io/webappsec-referrer-policy/#determine-requests-referrer", "Determine request's referrer")]
    [DataRow(ReferrerPolicy.Unset, "https://a.test/p?q#f", "https://a.test/x", "https://a.test/p?q")]
    [DataRow(ReferrerPolicy.Unset, "https://a.test/p?q", "https://b.test/x", "https://a.test/")]
    [DataRow(ReferrerPolicy.Unset, "https://a.test/p", "http://b.test/x", null)]
    [DataRow(ReferrerPolicy.Unset, "https://a.test/p", "http://localhost/x", "https://a.test/")]
    [DataRow(ReferrerPolicy.NoReferrer, "https://a.test/p", "https://a.test/x", null)]
    [DataRow(ReferrerPolicy.NoReferrerWhenDowngrade, "https://a.test/p", "https://b.test/x", "https://a.test/p")]
    [DataRow(ReferrerPolicy.NoReferrerWhenDowngrade, "https://a.test/p", "http://b.test/x", null)]
    [DataRow(ReferrerPolicy.SameOrigin, "https://a.test/p", "https://b.test/x", null)]
    [DataRow(ReferrerPolicy.SameOrigin, "https://a.test/p", "https://a.test/x", "https://a.test/p")]
    [DataRow(ReferrerPolicy.Origin, "https://u:p@a.test/p", "https://a.test/x", "https://a.test/")]
    [DataRow(ReferrerPolicy.StrictOrigin, "https://a.test/p", "http://a.test/x", null)]
    [DataRow(ReferrerPolicy.OriginWhenCrossOrigin, "https://a.test/p", "http://b.test/x", "https://a.test/")]
    [DataRow(ReferrerPolicy.UnsafeUrl, "https://u:p@a.test/p?q#f", "http://b.test/x", "https://a.test/p?q")]
    [DataRow(ReferrerPolicy.UnsafeUrl, "data:text/plain,x", "http://b.test/x", null)]
    public void Referrer_policy_decides_the_referer_value(ReferrerPolicy policy, string referrer, string target, string? expected)
    {
        Referrers.Determine(policy, UrlParser.Parse(referrer).Value, UrlParser.Parse(target).Value).Should().Be(expected);
    }

    [SpecFact]
    [Spec("referrer-policy", "https://w3c.github.io/webappsec-referrer-policy/#determine-requests-referrer", "Determine request's referrer")]
    public void A_referrer_longer_than_4096_bytes_is_reduced_to_its_origin()
    {
        var referrer = UrlParser.Parse("https://a.test/" + new string('x', 5000)).Value;

        Referrers.Determine(ReferrerPolicy.UnsafeUrl, referrer, UrlParser.Parse("https://a.test/").Value).Should().Be("https://a.test/");
    }

    [SpecFact]
    [Spec("referrer-policy", "https://w3c.github.io/webappsec-referrer-policy/#parse-referrer-policy-from-header", "Parse a referrer policy from a Referrer-Policy header")]
    public void The_last_recognized_referrer_policy_token_wins()
    {
        var headers = new HttpHeaders();
        headers.Add("Referrer-Policy", "no-referrer, unknown");
        headers.Add("Referrer-Policy", "origin, bogus");

        Referrers.ParseHeader(headers).Should().Be(ReferrerPolicy.Origin);
    }

    [SpecFact]
    [Spec("fetch", Headers, HeadersSection)]
    [DataRow("Cookie", "a", true)]
    [DataRow("sec-ch-ua", "a", true)]
    [DataRow("Proxy-Authorization", "a", true)]
    [DataRow("X-HTTP-Method-Override", "GET, trace", true)]
    [DataRow("X-HTTP-Method-Override", "PUT", false)]
    [DataRow("X-Custom", "a", false)]
    [DataRow("Accept", "a", false)]
    public void Forbidden_request_headers(string name, string value, bool forbidden)
    {
        FetchHeaderRules.IsForbiddenRequestHeader(name, value).Should().Be(forbidden);
    }

    [SpecFact]
    [Spec("fetch", "https://fetch.spec.whatwg.org/#concept-method-normalize", "Methods")]
    [DataRow("get", "GET")]
    [DataRow("Delete", "DELETE")]
    [DataRow("patch", "patch")]
    public void Normalizing_upper_cases_only_the_standard_methods(string method, string normalized)
    {
        FetchHeaderRules.NormalizeMethod(method).Should().Be(normalized);
    }

    [SpecFact]
    [Spec("fetch", Headers, HeadersSection)]
    [DataRow("Content-Type", "text/plain;charset=utf-8", true)]
    [DataRow("Content-Type", "application/json", false)]
    [DataRow("Content-Type", "text/plain; x=\"y\"", false)]
    [DataRow("Accept", "text/*", true)]
    [DataRow("Accept", "a{b}", false)]
    [DataRow("Accept-Language", "en-US,en;q=0.9", true)]
    [DataRow("Accept-Language", "en_US", false)]
    [DataRow("Range", "bytes=0-10", true)]
    [DataRow("Range", "bytes=10-1", false)]
    [DataRow("Range", "bytes=-10", false)]
    [DataRow("X-Custom", "a", false)]
    public void Cors_safelisted_request_headers(string name, string value, bool safelisted)
    {
        FetchHeaderRules.IsCorsSafelistedRequestHeader(name, value).Should().Be(safelisted);
    }

    [SpecFact]
    [Spec("fetch", Headers, HeadersSection)]
    public void Cors_unsafe_names_are_sorted_lower_case_and_include_oversized_safelisted_values()
    {
        var headers = new HttpHeaders();
        headers.Add("X-B", "1");
        headers.Add("x-a", "1");
        headers.Add("X-B", "2");
        headers.Add("Accept", "text/html");

        FetchHeaderRules.CorsUnsafeRequestHeaderNames(headers).Should().Equal("x-a", "x-b");

        headers.Add("Accept-Language", new string('a', 120));
        for (var i = 0; i < 8; i++)
        {
            headers.Add("Content-Language", new string('b', 120));
        }

        FetchHeaderRules.CorsUnsafeRequestHeaderNames(headers).Should().Equal("accept", "accept-language", "content-language", "x-a", "x-b");
    }

    [SpecFact]
    [Spec("fetch", "https://fetch.spec.whatwg.org/#cors-preflight-cache", "CORS-preflight cache")]
    public void The_preflight_cache_keeps_at_most_its_capacity()
    {
        var cache = new CorsPreflightCache(TimeProvider.System);
        var origin = TupleOrigin.From(Starling.Url.Origin.Of(Starling.Url.UrlParser.Parse("http://a.test").Value))!.Value;
        for (var i = 0; i < CorsPreflightCache.Capacity + 50; i++)
        {
            cache.AddMethod(origin, $"http://b.test/{i}", credentials: false, "PUT", 60);
        }

        cache.Count.Should().Be(CorsPreflightCache.Capacity);
        cache.MatchesMethod(origin, $"http://b.test/{CorsPreflightCache.Capacity + 49}", false, "PUT").Should().BeTrue();
        cache.MatchesMethod(origin, "http://b.test/1", true, "PUT").Should().BeFalse();
    }

    [SpecFact]
    [Spec("sri", "https://w3c.github.io/webappsec-subresource-integrity/#does-response-match-metadatalist", "Does response match metadataList")]
    [DataRow("", true)]
    [DataRow("md5-abc", true)]
    [DataRow("sha256-LCa0a2j/xo/5m0U8HTBBNBNCLXBkg7+g+YpeiGJm564=", true)]
    [DataRow("sha256-LCa0a2j_xo_5m0U8HTBBNBNCLXBkg7-g-YpeiGJm564", true)]
    [DataRow("SHA256-LCa0a2j/xo/5m0U8HTBBNBNCLXBkg7+g+YpeiGJm564=?opt", true)]
    [DataRow("sha256-wrong", false)]
    [DataRow("sha256-LCa0a2j/xo/5m0U8HTBBNBNCLXBkg7+g+YpeiGJm564= sha512-wrong", false)]
    public void Integrity_uses_the_strongest_algorithm(string metadata, bool matches)
    {
        Integrity.Matches("foo"u8, metadata).Should().Be(matches);
    }
}
