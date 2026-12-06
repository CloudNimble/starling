// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Html;
using Starling.Net;
using Starling.Spec;
using Starling.Url;

namespace Starling.Engine.Tests;

[TestClass]
public sealed class BlobUrlImageTests
{
    [SpecFact]
    [Spec("FileAPI", "https://w3c.github.io/FileAPI/#url-intro", "8.1 Introduction")]
    public async Task An_img_loads_a_blob_URL_from_the_session_store()
    {
        using var client = new StarlingHttpClient();
        var svg = """<svg xmlns="http://www.w3.org/2000/svg" width="7" height="5"><rect width="7" height="5" fill="red"/></svg>"""u8.ToArray();
        string url = client.BlobUrls.Add(new WebBlob(svg, "image/svg+xml"), Origin.Of(UrlParser.Parse("https://page.test").Value), new object());
        var document = HtmlParser.Parse($"""<body><img src="{url}"><img src="blob:https://page.test/00000000-0000-0000-0000-000000000000"></body>""");
        var images = document.GetElementsByTagName("img").ToList();
        var page = UrlParser.Parse("https://page.test/").Value;
        document.SetUrl(page, aboutBaseUrl: null);
        using var fetcher = new ImageFetcher(NullLoggerFactory.Instance, client, TestFetchClients.Create(page, Origin.Of(page)), ImageLoadLimits.Default);

        await fetcher.FetchAllAsync(document, CancellationToken.None);

        fetcher.TryResolve(images[0], out var loaded).Should().BeTrue();
        loaded.Natural.Should().Be(NaturalSize.Of(7, 5));
        fetcher.TryResolve(images[1], out _).Should().BeFalse();
    }
}
