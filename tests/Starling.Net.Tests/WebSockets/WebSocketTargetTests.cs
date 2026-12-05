// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Net.WebSockets;
using Starling.Spec;
using Starling.Url;

namespace Starling.Net.Tests.WebSockets;

[TestClass]
public sealed class WebSocketTargetTests
{
    private const string ConstructorUrl = "https://websockets.spec.whatwg.org/#dom-websocket-websocket";
    private const string ConstructorSection = "3.1 The WebSocket interface";
    private static readonly Url.Url Base = UrlParser.Parse("https://example.test/app/page.html").Value;

    [SpecFact]
    [Spec("websockets", ConstructorUrl, ConstructorSection)]
    [DataRow("ws://example.test/chat", "ws://example.test/chat")]
    [DataRow("wss://example.test:8443/a?b=c", "wss://example.test:8443/a?b=c")]
    [DataRow("http://example.test/chat", "ws://example.test/chat")]
    [DataRow("https://example.test/chat", "wss://example.test/chat")]
    [DataRow("HTTPS://EXAMPLE.test:443/x", "wss://example.test/x")]
    [DataRow("/socket", "wss://example.test/socket")]
    [DataRow("socket?q", "wss://example.test/app/socket?q")]
    public void Url_parses_against_the_base_and_maps_http_schemes(string input, string expected)
    {
        var result = WebSocketTarget.Parse(input, Base, []);

        result.IsOk.Should().BeTrue();
        result.Value.Url.ToString().Should().Be(expected);
    }

    [SpecFact]
    [Spec("websockets", ConstructorUrl, ConstructorSection)]
    [DataRow("ftp://example.test/")]
    [DataRow("file:///tmp/x")]
    [DataRow("data:text/plain,x")]
    [DataRow("javascript:alert(1)")]
    [DataRow("ws://example.test/#")]
    [DataRow("ws://example.test/#frag")]
    [DataRow("/relative#frag")]
    [DataRow("ws://exa mple.test/")]
    [DataRow("http://[::1")]
    public void Url_with_other_scheme_fragment_or_parse_failure_is_rejected(string input)
    {
        WebSocketTarget.Parse(input, Base, []).IsErr.Should().BeTrue();
    }

    [SpecFact]
    [Spec("websockets", ConstructorUrl, ConstructorSection)]
    public void Relative_url_without_a_base_is_rejected()
    {
        WebSocketTarget.Parse("/socket", null, []).IsErr.Should().BeTrue();
    }

    [SpecFact]
    [Spec("websockets", ConstructorUrl, ConstructorSection)]
    public void Valid_protocols_keep_their_order()
    {
        var result = WebSocketTarget.Parse("wss://example.test/", Base, ["chat", "superchat.v2", "x-!#$%&'*+-.^_`|~"]);

        result.Value.Protocols.Should().Equal("chat", "superchat.v2", "x-!#$%&'*+-.^_`|~");
    }

    [SpecFact]
    [Spec("websockets", ConstructorUrl, ConstructorSection)]
    [DataRow("")]
    [DataRow("a b")]
    [DataRow("a,b")]
    [DataRow("a/b")]
    [DataRow("a\"b")]
    [DataRow("{a}")]
    [DataRow("a\tb")]
    [DataRow("café")]
    [DataRow("a\u007fb")]
    public void Protocol_that_is_not_a_token_is_rejected(string protocol)
    {
        WebSocketTarget.Parse("wss://example.test/", Base, ["ok", protocol]).IsErr.Should().BeTrue();
    }

    [SpecFact]
    [Spec("websockets", ConstructorUrl, ConstructorSection)]
    [DataRow("echo", "echo")]
    [DataRow("echo", "eCho")]
    public void Repeated_protocol_is_rejected(string first, string second)
    {
        WebSocketTarget.Parse("wss://example.test/", Base, [first, second]).IsErr.Should().BeTrue();
    }
}
