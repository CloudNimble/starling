using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Net.Http.Cookies;
namespace Starling.Bindings.Tests;

[TestClass]
public sealed class CookieTests
{
    [TestMethod]
    [DataRow("get")]
    [DataRow("set")]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#es-attributes", "3.7.3")]
    public void Cookie_accessor_rejects_a_non_document_receiver(string accessor)
    {
        var (runtime, _, _) = BuildEnv("https://example.com/");
        Eval(runtime, $$"""
            var access = Object.getOwnPropertyDescriptor(Document.prototype, 'cookie').{{accessor}};
            result = false;
            try { access.call({}, 'bad=x'); } catch (error) { result = error instanceof TypeError; }
            """).AsBool.Should().BeTrue();
    }

    [TestMethod]
    [Starling.Spec.Spec("webidl", "https://webidl.spec.whatwg.org/#es-USVString")]
    public void Borrowed_cookie_setter_converts_input_and_uses_receiver_document_jar()
    {
        var (runtime, _, _) = BuildEnv("https://first.example/");
        var (other, otherDoc, _) = BuildEnv("https://second.example/");
        runtime.SetGlobal("otherDocument", JsValue.Object(DomWrappers.Wrap(other.Realm, otherDoc)));
        Eval(runtime, """
            var cookie = Object.getOwnPropertyDescriptor(Document.prototype, 'cookie');
            cookie.set.call(otherDocument, { toString() { return 'k=other; Path=/'; } });
            result = cookie.get.call(otherDocument) + ':' + document.cookie;
            """).AsString.Should().Be("k=other:");
    }

    [TestMethod]
    public void Document_cookie_is_empty_with_no_jar()
    {
        var runtime = BuildEnvWithoutJar("https://example.com/");
        Eval(runtime, "result = document.cookie;").AsString.Should().Be("");
        // Setter is a silent no-op when no jar is wired.
        Eval(runtime, "document.cookie = 'x=1'; result = document.cookie;")
            .AsString.Should().Be("");
    }

    [TestMethod]
    public void Setter_stores_then_getter_serializes()
    {
        var (runtime, _, _) = BuildEnv("https://example.com/");
        Eval(runtime, "document.cookie = 'session=abc; Path=/'; result = document.cookie;")
            .AsString.Should().Be("session=abc");
    }

    [TestMethod]
    public void Multiple_cookies_join_with_semicolon()
    {
        var (runtime, _, _) = BuildEnv("https://example.com/");
        Eval(runtime, """
            document.cookie = 'a=1; Path=/';
            document.cookie = 'b=2; Path=/';
            result = document.cookie;
        """).AsString.Should().Be("a=1; b=2");
    }

    [TestMethod]
    public void Cookies_set_via_http_are_visible_to_script()
    {
        var (runtime, _, jar) = BuildEnv("https://example.com/");
        jar.StoreFromHeaders(Starling.Url.UrlParser.Parse("https://example.com/").Value,
            new[] { "from_http=yes; Path=/" });
        Eval(runtime, "result = document.cookie;").AsString.Should().Be("from_http=yes");
    }

    [TestMethod]
    public void Cookies_set_via_script_round_trip_to_jar()
    {
        var (runtime, _, jar) = BuildEnv("https://example.com/");
        Eval(runtime, "document.cookie = 'k=v; Path=/';");
        jar.BuildCookieHeader(Starling.Url.UrlParser.Parse("https://example.com/").Value)
            .Should().Be("k=v");
    }

    [TestMethod]
    public void Cookie_setter_silently_drops_malformed_input()
    {
        var (runtime, _, _) = BuildEnv("https://example.com/");
        Eval(runtime, "document.cookie = 'no-equals-here'; result = document.cookie;")
            .AsString.Should().Be("");
    }

    [TestMethod]
    public void Cookies_from_other_origin_not_visible()
    {
        var (runtimeA, _, jarShared) = BuildEnv("https://a.example.com/");
        Eval(runtimeA, "document.cookie = 'k=a; Path=/';");

        var (runtimeB, _, _) = BuildEnv("https://b.example.com/", jar: jarShared);
        Eval(runtimeB, "result = document.cookie;").AsString.Should().Be("");
    }

    [TestMethod]
    [DataRow("https://example.com/", "k=v; HttpOnly")]
    [DataRow("http://example.com/", "k=v; Secure")]
    [DataRow("https://sub.example.com/", "k=v; Domain=other.example")]
    [DataRow("https://example.co.uk/", "k=v; Domain=co.uk")]
    [DataRow("http://example.com/", "__Secure-k=v; Secure")]
    [DataRow("https://example.com/", "__Host-k=v; Secure; Path=/; Domain=example.com")]
    [Starling.Spec.Spec("rfc6265bis", "https://httpwg.org/http-extensions/draft-ietf-httpbis-rfc6265bis.html#name-storage-model", "5.7")]
    public void Setter_ignores_cookies_a_non_http_api_must_not_store(string url, string cookie)
    {
        var (runtime, _, jar) = BuildEnv(url);
        runtime.SetGlobal("cookie", JsValue.String(cookie));
        Eval(runtime, "document.cookie = cookie;");
        jar.Count.Should().Be(0);
    }

    [TestMethod]
    [Starling.Spec.Spec("rfc6265bis", "https://httpwg.org/http-extensions/draft-ietf-httpbis-rfc6265bis.html#name-retrieval-algorithm", "5.8.3")]
    public void Getter_omits_http_only_cookies()
    {
        var (runtime, _, jar) = BuildEnv("https://example.com/");
        jar.StoreFromHeaders(Starling.Url.UrlParser.Parse("https://example.com/").Value,
            ["visible=1; Path=/", "session=2; Path=/; HttpOnly"]);
        Eval(runtime, "result = document.cookie;").AsString.Should().Be("visible=1");
    }

    [TestMethod]
    [Starling.Spec.Spec("rfc6265bis", "https://httpwg.org/http-extensions/draft-ietf-httpbis-rfc6265bis.html#name-storage-model", "5.7")]
    public void Setter_cannot_replace_an_http_only_cookie()
    {
        var (runtime, _, jar) = BuildEnv("https://example.com/");
        var url = Starling.Url.UrlParser.Parse("https://example.com/").Value;
        jar.StoreFromHeaders(url, ["session=server; Path=/; HttpOnly"]);
        Eval(runtime, "document.cookie = 'session=script; Path=/';");
        jar.BuildCookieHeader(url).Should().Be("session=server");
    }

    [TestMethod]
    [DataRow("file://example.com/page.html")]
    [DataRow("about:blank")]
    [DataRow("data:text/html,page")]
    [Starling.Spec.Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-document-cookie", "3.1.5")]
    public void Documents_without_an_http_url_neither_read_nor_write_cookies(string url)
    {
        var (runtime, _, jar) = BuildEnv(url);
        var http = Starling.Url.UrlParser.Parse("http://example.com/").Value;
        jar.StoreFromHeaders(http, ["k=v; Path=/"]);
        Eval(runtime, "document.cookie = 'written=1; Path=/'; result = document.cookie;").AsString.Should().Be("");
        jar.BuildCookieHeader(http).Should().Be("k=v");
    }

    [TestMethod]
    [Starling.Spec.Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-document-cookie", "3.1.5")]
    public void Cookie_uses_the_current_document_url_after_push_state()
    {
        var (runtime, _, jar) = BuildEnv("https://example.com/");
        jar.StoreFromHeaders(Starling.Url.UrlParser.Parse("https://example.com/app/").Value, ["k=v; Path=/app"]);
        Eval(runtime, "history.pushState(null, '', '/app/page'); result = document.cookie;").AsString.Should().Be("k=v");
    }

    private static (JsRuntime Runtime, Document Doc, CookieJar Jar) BuildEnv(string url, CookieJar? jar = null)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        var resolvedJar = jar ?? new CookieJar();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create(url), new WindowInstallOptions(CookieJar: resolvedJar));
        return (runtime, doc, resolvedJar);
    }

    private static JsRuntime BuildEnvWithoutJar(string url)
    {
        var doc = new Document();
        doc.AppendChild(doc.CreateElement("html"));
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create(url));
        return runtime;
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }
}
