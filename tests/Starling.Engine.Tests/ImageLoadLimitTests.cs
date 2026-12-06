// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Common.Image;
using Starling.Html;
using Starling.Net;
using Starling.Url;

namespace Starling.Engine.Tests;

/// <summary>The bounds an <see cref="ImageFetcher"/> holds a page to.</summary>
[TestClass]
public sealed class ImageLoadLimitTests
{
    private static async Task<List<bool>> LoadAsync(ImageRouteServer server, ImageLoadLimits limits, params string[] paths)
    {
        using var client = new StarlingHttpClient();
        var document = HtmlParser.Parse("<body>" + string.Concat(paths.Select(p => $"<img src=\"{p}\">")) + "</body>");
        var page = UrlParser.Parse(server.Origin + "/").Value;
        document.SetUrl(page, aboutBaseUrl: null);
        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, client, TestFetchClients.Create(page, Origin.Of(page)), limits);

        await fetcher.FetchAllAsync(document, CancellationToken.None);

        return document.GetElementsByTagName("img").Select(img => fetcher.TryResolve(img, out _)).ToList();
    }

    [TestMethod]
    public async Task A_response_past_the_size_cap_does_not_load()
    {
        using var server = await ImageRouteServer.StartAsync();
        server.Svg("/small.svg", 2, 2, "red");
        var padded = ImageRouteServer.SvgText(2, 2, "red").Replace("<rect", "<!--" + new string('x', 4096) + "--><rect", StringComparison.Ordinal);
        server.Raw("/large.svg", () => ImageRouteServer.Response(200, "image/svg+xml", Encoding.UTF8.GetBytes(padded)));

        var loaded = await LoadAsync(server, new ImageLoadLimits(4, 1024, 1 << 30), "/small.svg", "/large.svg");

        loaded.Should().Equal(true, false);
    }

    [TestMethod]
    public async Task Images_past_the_decoded_budget_do_not_load()
    {
        using var server = await ImageRouteServer.StartAsync();
        server.Svg("/a.svg", 10, 10, "red");
        server.Svg("/b.svg", 10, 10, "blue");

        // Each image decodes to 10 x 10 x 4 = 400 bytes. The budget holds one.
        var loaded = await LoadAsync(server, new ImageLoadLimits(1, 1 << 20, 600), "/a.svg", "/b.svg");

        loaded.Count(static ok => ok).Should().Be(1);
    }

    [TestMethod]
    public async Task Canvas_pixels_and_images_share_the_page_budget()
    {
        using var server = await ImageRouteServer.StartAsync();
        server.Svg("/a.svg", 10, 10, "red");
        using var client = new StarlingHttpClient();
        var document = HtmlParser.Parse("<body><img src=\"/a.svg\"></body>");
        var page = UrlParser.Parse(server.Origin + "/").Value;
        document.SetUrl(page, aboutBaseUrl: null);
        var pixels = new PixelBudget(600);
        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, client, TestFetchClients.Create(page, Origin.Of(page)), new ImageLoadLimits(1, 1 << 20, 1 << 30), frames: null, pixels);
        var canvas = new PixelScope(pixels);

        // A canvas holds 400 of the 600 bytes, so the 400-byte image does not load until it lets go.
        var held = canvas.TryLease(400, static () => new byte[400]);
        await fetcher.FetchAllAsync(document, CancellationToken.None);
        var loadedWhileHeld = fetcher.TryResolve(document.GetElementsByTagName("img")[0], out _);
        held!.Release();
        document.GetElementsByTagName("img")[0].SetAttribute("src", "/b.svg");
        server.Svg("/b.svg", 10, 10, "blue");
        await fetcher.FetchAllAsync(document, CancellationToken.None);

        loadedWhileHeld.Should().BeFalse();
        fetcher.TryResolve(document.GetElementsByTagName("img")[0], out _).Should().BeTrue();
        canvas.TryLease(400, static () => new byte[400]).Should().BeNull();
    }

    [TestMethod]
    public async Task Fetches_wait_for_a_free_connection_slot()
    {
        var routes = new Dictionary<string, Route>();
        var paths = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            routes[$"/i{i}.svg"] = new Route("image/svg+xml", ImageRouteServer.SvgText(2, 2, "red"), 40);
            paths.Add($"/i{i}.svg");
        }

        using var server = new ConcurrencyTrackingServer(routes);
        using var client = new StarlingHttpClient();
        var document = HtmlParser.Parse("<body>" + string.Concat(paths.Select(p => $"<img src=\"{p}\">")) + "</body>");
        var page = UrlParser.Parse($"http://127.0.0.1:{server.Port}/").Value;
        document.SetUrl(page, aboutBaseUrl: null);
        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, client, TestFetchClients.Create(page, Origin.Of(page)), new ImageLoadLimits(2, 1 << 20, 1 << 30));

        await fetcher.FetchAllAsync(document, CancellationToken.None);

        document.GetElementsByTagName("img").All(img => fetcher.TryResolve(img, out _)).Should().BeTrue();
        server.MaxConcurrency.Should().BeLessThanOrEqualTo(2);
    }
}
