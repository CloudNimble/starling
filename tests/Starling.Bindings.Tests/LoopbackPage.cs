// SPDX-License-Identifier: Apache-2.0
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Bindings.Backend;
using Starling.Dom;
using Starling.Js.Hosting;
using Starling.Net;
using Starling.Net.Http.Cookies;
using Starling.Url;

namespace Starling.Bindings.Tests;

/// <summary>
/// A page script session whose document lives at <c>url</c>, usually a
/// loopback server in the test process. Scripts append to a log with
/// <c>log(value)</c>. The client has a cookie jar, so <c>document.cookie</c>
/// and network requests share cookies.
/// </summary>
internal sealed class LoopbackPage : IDisposable
{
    private readonly Element _html;

    public LoopbackPage(string url)
    {
        Http = new StarlingHttpClient(new StarlingHttpClientOptions { CookieJar = new CookieJar() });
        var document = new Document();
        _html = document.CreateElement("html");
        document.AppendChild(_html);
        _html.AppendChild(document.CreateElement("head"));
        _html.AppendChild(document.CreateElement("body"));

        Session = new StarlingScriptEngineFactory().CreateSession(new ScriptSessionOptions(
            Document: document,
            BaseUrl: UrlParser.Parse(url).Value,
            Fetcher: static (_, _, _) => Task.FromResult<string?>(null),
            Http: Http,
            LayoutHost: null,
            LoggerFactory: NullLoggerFactory.Instance)
        {
            CanvasHost = null,
            WindowState = WindowState.Create(url),
            DevicePixelRatio = 1,
        });
        Session.ConsoleSink = (level, message) =>
        {
            if (level == ConsoleLevel.Error)
            {
                Errors.Add(message);
            }
        };
        Run("""
            globalThis.log = function (value) {
                var root = document.documentElement, previous = root.getAttribute('data-log');
                root.setAttribute('data-log', previous === null ? String(value) : previous + ';' + value);
            };
            """);
    }

    public StarlingHttpClient Http { get; }

    public IScriptSession Session { get; }

    public List<string> Errors { get; } = [];

    /// <summary>Every value passed to <c>log()</c>, in order.</summary>
    public string[] Log => _html.GetAttribute("data-log")?.Split(';') ?? [];

    public void Run(string source) => Session.RunClassicScript(source, "loopback-test.js");

    /// <summary>Pumps the session, waiting on real time while it is idle,
    /// until <paramref name="done"/> holds.</summary>
    public async Task PumpUntil(Func<bool> done, int timeoutMs = 10_000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (clock.ElapsedMilliseconds > timeoutMs)
            {
                throw new TimeoutException($"Condition not met. Log: {string.Join(" | ", Log)}. Errors: {string.Join(" | ", Errors)}");
            }

            if (!Session.PumpOnce())
            {
                await Task.Delay(5);
            }
        }
    }

    /// <summary>Pumps until the log has <paramref name="count"/> entries.</summary>
    public Task PumpUntilLogged(int count, int timeoutMs = 10_000) => PumpUntil(() => Log.Length >= count, timeoutMs);

    /// <summary>Pumps for <paramref name="milliseconds"/> of real time.</summary>
    public async Task PumpFor(int milliseconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds)
        {
            if (!Session.PumpOnce())
            {
                await Task.Delay(5);
            }
        }
    }

    public void Dispose()
    {
        Session.Dispose();
        Http.Dispose();
    }
}
