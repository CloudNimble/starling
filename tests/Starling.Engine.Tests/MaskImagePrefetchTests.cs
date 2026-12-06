using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Css;
using Starling.Css.Parser;
using StarlingUrl = Starling.Url.Url;
using Starling.Url;

namespace Starling.Engine.Tests;

/// <summary>
/// The background prefetch pass also has to prefetch <c>mask-image</c> URLs (and
/// the <c>url()</c>s behind custom properties a <c>mask-image: var(--x)</c>
/// reads), or <see cref="ImageFetcher.TryResolveUrl"/> misses at paint time and
/// the mask silently does not apply — the exact reason angular.dev's masked glow
/// rendered as a solid blob.
/// </summary>
[TestClass]
public sealed class MaskImagePrefetchTests
{
    // A data: URI that decodes through the managed SVG decoder (no network).
    private static string SvgDataUri()
    {
        const string svg =
            "<svg xmlns='http://www.w3.org/2000/svg' width='4' height='4'>" +
            "<rect width='4' height='4' fill='black'/></svg>";
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }

    private static ImageFetcher NewFetcher()
        => new(NullLoggerFactory.Instance,
            () => throw new InvalidOperationException("data: URIs must not hit the network"), TestFetchClients.Create(UrlParser.Parse("about:blank").Value, Origin.NewOpaque()), ImageLoadLimits.Default);

    private static async Task PrefetchAsync(ImageFetcher fetcher, string css)
    {
        var sheet = CssParser.ParseStyleSheet(css, StyleOrigin.Author);
        await fetcher.FetchBackgroundsAsync(
            document: null, [(sheet, (StarlingUrl?)null)], documentBaseUrl: null, deviceScale: 1, CancellationToken.None);
    }

    [TestMethod]
    public async Task Mask_image_url_is_prefetched_and_resolvable()
    {
        var uri = SvgDataUri();
        using var fetcher = NewFetcher();
        await PrefetchAsync(fetcher, $".x {{ mask-image: url(\"{uri}\"); }}");

        fetcher.TryResolveUrl(uri, out var image).Should().BeTrue(
            "a mask-image url() must be prefetched so paint can resolve it");
        image.Natural.Width.Should().Be(4);
    }

    [TestMethod]
    public async Task Webkit_mask_image_url_is_prefetched()
    {
        var uri = SvgDataUri();
        using var fetcher = NewFetcher();
        await PrefetchAsync(fetcher, $".x {{ -webkit-mask-image: url(\"{uri}\"); }}");

        fetcher.TryResolveUrl(uri, out _).Should().BeTrue();
    }

    [TestMethod]
    public async Task Custom_property_url_behind_var_mask_is_prefetched()
    {
        // The angular.dev shape: the url() lives on a custom property and the
        // mask-image only references it via var(). The raw url() is on --pattern,
        // so the prefetch must scan custom properties too.
        var uri = SvgDataUri();
        using var fetcher = NewFetcher();
        await PrefetchAsync(fetcher,
            $":root {{ --pattern: url(\"{uri}\"); }} .x {{ mask-image: var(--pattern); }}");

        fetcher.TryResolveUrl(uri, out _).Should().BeTrue(
            "a url() carried by a custom property (read via var() in mask-image) must be prefetched");
    }

    [TestMethod]
    [DataRow("border-image: url(\"{0}\") 1 round")]
    [DataRow("border-image-source: url(\"{0}\")")]
    [DataRow("list-style-image: url(\"{0}\")")]
    [DataRow("list-style: square url(\"{0}\") inside")]
    public async Task Border_and_list_marker_image_urls_are_prefetched(string declaration)
    {
        // CSS Backgrounds 3 §6.2 and CSS Lists 3 §3.1: these images paint
        // from the first frame, so the prefetch pass fetches them too.
        var uri = SvgDataUri();
        using var fetcher = NewFetcher();
        await PrefetchAsync(fetcher, ".x { " + string.Format(System.Globalization.CultureInfo.InvariantCulture, declaration, uri) + "; }");

        fetcher.TryResolveUrl(uri, out _).Should().BeTrue();
    }

    [TestMethod]
    public async Task Background_image_set_candidate_is_prefetched()
    {
        // CSS Images 4 §2.4: the url inside image-set() is the image paint uses.
        var uri = SvgDataUri();
        using var fetcher = NewFetcher();
        await PrefetchAsync(fetcher, $".x {{ background-image: image-set(url(\"{uri}\") 1x); }}");

        fetcher.TryResolveUrl(uri, out _).Should().BeTrue();
    }

    [TestMethod]
    public async Task Image_set_prefetches_the_option_for_the_device_scale()
    {
        // CSS Images 4 §2.4: a 2x display uses the 2x option, and an option
        // whose type() this host cannot decode is never chosen.
        var oneX = SvgDataUri();
        var twoX = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(
            "<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'><rect width='8' height='8'/></svg>"));
        using var fetcher = NewFetcher();
        var sheet = CssParser.ParseStyleSheet(
            $".x {{ background-image: image-set(url(\"{oneX}\") 1x, url(\"{twoX}\") 2x, url(\"data:image/x-none;base64,AA==\") type(\"image/x-none\") 3x); }}",
            StyleOrigin.Author);
        await fetcher.FetchBackgroundsAsync(document: null, [(sheet, (StarlingUrl?)null)], documentBaseUrl: null, deviceScale: 3, CancellationToken.None);

        fetcher.TryResolveUrl(twoX, out var image).Should().BeTrue();
        image.Natural.Width.Should().Be(8);
        fetcher.TryResolveUrl(oneX, out _).Should().BeFalse();
    }
}
