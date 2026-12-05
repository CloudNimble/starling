// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Net.Http;
using Starling.Spec;

namespace Starling.Net.Tests.Http;

[TestClass]
public sealed class CorsCheckTests
{
    private const string Url = "https://fetch.spec.whatwg.org/#cors-check";
    private const string Section = "3.2.3 CORS check";
    private const string Origin = "http://page.test";

    [SpecFact]
    [Spec("fetch", Url, Section)]
    [DataRow(null, null, false, false)]
    [DataRow("*", null, false, true)]
    [DataRow("*", "true", true, false)]
    [DataRow(Origin, null, false, true)]
    [DataRow(Origin, null, true, false)]
    [DataRow(Origin, "true", true, true)]
    [DataRow(Origin, "True", true, false)]
    [DataRow("http://other.test", "true", true, false)]
    [DataRow("http://page.test/", null, false, false)]
    [DataRow("null", null, false, false)]
    public void Allow_origin_and_allow_credentials_decide_access(string? allowOrigin, string? allowCredentials, bool credentials, bool expected)
    {
        var headers = new HttpHeaders();
        if (allowOrigin is not null)
        {
            headers.Add("Access-Control-Allow-Origin", allowOrigin);
        }

        if (allowCredentials is not null)
        {
            headers.Add("Access-Control-Allow-Credentials", allowCredentials);
        }

        CorsCheck.Passes(headers, Origin, credentials).Should().Be(expected);
    }

    [SpecFact]
    [Spec("fetch", Url, Section)]
    public void Tainted_origin_matches_only_null()
    {
        var headers = new HttpHeaders();
        headers.Add("Access-Control-Allow-Origin", "null");

        CorsCheck.Passes(headers, "null", credentialsIncluded: false).Should().BeTrue();
    }

    [SpecFact]
    [Spec("fetch", Url, Section)]
    public void Repeated_allow_origin_fails()
    {
        var headers = new HttpHeaders();
        headers.Add("Access-Control-Allow-Origin", Origin);
        headers.Add("Access-Control-Allow-Origin", Origin);

        CorsCheck.Passes(headers, Origin, credentialsIncluded: false).Should().BeFalse();
    }
}
