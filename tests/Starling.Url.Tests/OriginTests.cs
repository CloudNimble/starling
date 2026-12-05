// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Url.Tests;

[TestClass]
public sealed class OriginTests
{
    private const string OriginUrl = "https://html.spec.whatwg.org/multipage/browsers.html#origin";

    [SpecFact]
    [Spec("html", OriginUrl, "7.1.1 Origins")]
    [DataRow("https://a.test/x", "https://a.test:443/y", true)]
    [DataRow("http://a.test:8080/", "http://a.test:8080/z", true)]
    [DataRow("http://a.test/", "https://a.test/", false)]
    [DataRow("http://a.test/", "http://a.test:81/", false)]
    [DataRow("http://a.test/", "http://b.test/", false)]
    public void Tuple_origins_compare_scheme_host_and_port(string first, string second, bool same)
    {
        (Of(first) == Of(second)).Should().Be(same);
        Of(first).Equals(Of(second)).Should().Be(same);
    }

    [SpecFact]
    [Spec("html", OriginUrl, "7.1.1 Origins")]
    [DataRow("file:///tmp/a.html", "file:///tmp/b.html")]
    [DataRow("data:text/html,a", "data:text/html,a")]
    [DataRow("file:///tmp/a.html", "data:text/html,a")]
    public void Opaque_origins_with_the_same_serialization_differ(string first, string second)
    {
        var a = Of(first);
        var b = Of(second);

        a.Serialize().Should().Be("null");
        b.Serialize().Should().Be("null");
        var sameInstance = a;
        (a == b).Should().BeFalse();
        (a == sameInstance).Should().BeTrue();
    }

    [SpecFact]
    [Spec("url", "https://url.spec.whatwg.org/#concept-url-origin", "4.7 Origin")]
    [DataRow("https://a.test:8443/p?q#f", "https://a.test:8443")]
    [DataRow("http://a.test:80/", "http://a.test")]
    [DataRow("blob:https://a.test/0b8c", "https://a.test")]
    [DataRow("blob:data:text/plain,x", "null")]
    [DataRow("about:blank", "null")]
    public void Serialize_gives_the_ascii_serialization(string url, string serialized) =>
        Of(url).Serialize().Should().Be(serialized);

    [SpecFact]
    [Spec("html", OriginUrl, "7.1.1 Origins")]
    public void A_null_reference_equals_only_null()
    {
        var origin = Of("https://a.test/");

        (origin == null).Should().BeFalse();
        (null == origin).Should().BeFalse();
        ((Origin?)null == null).Should().BeTrue();
    }

    [SpecFact]
    [Spec("secure-contexts", SecureContextsUrl, "3.1 Is origin potentially trustworthy?")]
    [DataRow("https://a.test/", true)]
    [DataRow("wss://a.test/", true)]
    [DataRow("http://a.test/", false)]
    [DataRow("ws://a.test/", false)]
    [DataRow("ftp://a.test/", false)]
    [DataRow("http://127.0.0.1:8088/", true)]
    [DataRow("http://127.9.8.7/", true)]
    [DataRow("http://128.0.0.1/", false)]
    [DataRow("http://localhost/", true)]
    [DataRow("http://localhost./", true)]
    [DataRow("http://app.localhost/", true)]
    [DataRow("http://app.localhost./", true)]
    [DataRow("http://localhost.example/", false)]
    [DataRow("http://127.example.com/", false)]
    [DataRow("data:text/html,x", false)]
    public void Origins_are_potentially_trustworthy_by_scheme_and_host(string url, bool trustworthy) =>
        Of(url).IsPotentiallyTrustworthy.Should().Be(trustworthy);

    [SpecFact]
    [Spec("secure-contexts", SecureContextsUrl, "3.2 Is url potentially trustworthy?")]
    [DataRow("about:blank", true)]
    [DataRow("about:srcdoc", true)]
    [DataRow("about:config", false)]
    [DataRow("data:text/html,x", true)]
    [DataRow("file:///tmp/a.html", true)]
    [DataRow("blob:https://a.test/0b8c", true)]
    [DataRow("blob:http://a.test/0b8c", false)]
    [DataRow("blob:http://localhost/0b8c", true)]
    [DataRow("javascript:void(0)", false)]
    [DataRow("https://a.test/", true)]
    [DataRow("http://a.test/", false)]
    [DataRow("http://127.0.0.1/", true)]
    public void Urls_are_potentially_trustworthy_by_url_then_by_origin(string url, bool trustworthy) =>
        UrlParser.Parse(url).Value.IsPotentiallyTrustworthy.Should().Be(trustworthy);

    private const string SecureContextsUrl = "https://w3c.github.io/webappsec-secure-contexts/#is-origin-trustworthy";

    private static Origin Of(string url) => Origin.Of(UrlParser.Parse(url).Value);
}
