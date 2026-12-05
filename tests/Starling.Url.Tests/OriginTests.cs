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

    private static Origin Of(string url) => Origin.Of(UrlParser.Parse(url).Value);
}
