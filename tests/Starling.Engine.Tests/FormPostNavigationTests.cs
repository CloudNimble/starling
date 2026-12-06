// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Starling.Engine.Tests;

[TestClass]
public sealed class FormPostNavigationTests
{
    private static readonly RenderOptions Options = new(new ViewportSize(400, 300), 16f);
    private static readonly FormPost Post = new(Encoding.UTF8.GetBytes("q=caf%C3%A9&n=2"), "application/x-www-form-urlencoded");

    // A form on a page of the target's origin.
    private static Js.Hosting.NavigationInitiator From(string url)
    {
        var parsed = Url.UrlParser.Parse(url).Value;
        return new Js.Hosting.NavigationInitiator(Url.Origin.Of(parsed), parsed, Net.Fetch.ReferrerPolicy.Unset, UserActivation: true)
        {
            Creator = new Js.Hosting.CreatorEnvironment(Url.Origin.Of(parsed), parsed, parsed),
        };
    }

    [TestMethod]
    public async Task A_post_sends_its_body_and_shows_the_response()
    {
        using var server = await StubHttpServer.StartAsync(static request => Page(Describe(request)));
        using var session = new BrowserSession(NullLoggerFactory.Instance);

        var result = await session.PostInteractiveAsync($"http://localhost:{server.Port}/submit", Post, From($"http://localhost:{server.Port}/submit"), Options, null, CancellationToken.None);

        using var page = result.Value;
        page.Document.Body!.TextContent.Should().Be("POST /submit application/x-www-form-urlencoded q=caf%C3%A9&n=2");
        session.History.Current.Should().Be($"http://localhost:{server.Port}/submit");
    }

    [TestMethod]
    public async Task A_303_after_a_post_continues_with_get()
    {
        using var server = await StubHttpServer.StartAsync(static request => request.StartsWith("POST /submit ", StringComparison.Ordinal)
            ? Redirect(303, "/done")
            : Page(Describe(request)));
        using var session = new BrowserSession(NullLoggerFactory.Instance);

        var result = await session.PostInteractiveAsync($"http://localhost:{server.Port}/submit", Post, From($"http://localhost:{server.Port}/submit"), Options, null, CancellationToken.None);

        using var page = result.Value;
        page.Document.Body!.TextContent.Should().Be("GET /done - ");
    }

    [TestMethod]
    public async Task A_307_after_a_post_posts_the_body_again()
    {
        using var server = await StubHttpServer.StartAsync(static request => request.StartsWith("POST /submit ", StringComparison.Ordinal)
            ? Redirect(307, "/again")
            : Page(Describe(request)));
        using var session = new BrowserSession(NullLoggerFactory.Instance);

        var result = await session.PostInteractiveAsync($"http://localhost:{server.Port}/submit", Post, From($"http://localhost:{server.Port}/submit"), Options, null, CancellationToken.None);

        using var page = result.Value;
        page.Document.Body!.TextContent.Should().Be("POST /again application/x-www-form-urlencoded q=caf%C3%A9&n=2");
    }

    [TestMethod]
    public async Task A_post_to_a_file_url_fails()
    {
        using var session = new BrowserSession(NullLoggerFactory.Instance);

        var result = await session.PostInteractiveAsync("file:///tmp/form.html", Post, From("file:///tmp/form.html"), Options, null, CancellationToken.None);

        result.Error.Message.Should().Be("Cannot post to 'file' URLs.");
        session.History.Current.Should().BeNull();
    }

    // "<method> <path> <content type or -> <body>"
    private static string Describe(string request)
    {
        var lines = request.Split("\r\n");
        var requestLine = lines[0].Split(' ');
        var contentType = lines.FirstOrDefault(static l => l.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))?["Content-Type:".Length..].Trim() ?? "-";
        var body = request[(request.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..];
        return $"{requestLine[0]} {requestLine[1]} {contentType} {body}";
    }

    private static byte[] Page(string text)
    {
        var body = Encoding.UTF8.GetBytes($"<!doctype html><body>{text}</body>");
        return [.. Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), .. body];
    }

    private static byte[] Redirect(int status, string location) =>
        Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Moved\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
}
