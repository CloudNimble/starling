// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using static Starling.Codecs.Tests.TestImages;

namespace Starling.Codecs.Tests;

[TestClass]
public sealed class ImageDecodeSupportTests
{
    [TestMethod]
    public void ManagedFormatsDecodeOnEveryHost()
    {
        ImageDecodeSupport.CanDecode("image/gif").Should().BeTrue();
        ImageDecodeSupport.CanDecode("image/bmp").Should().BeTrue();
        ImageDecodeSupport.CanDecode("image/x-icon").Should().BeTrue();
        ImageDecodeSupport.CanDecode("image/vnd.microsoft.icon").Should().BeTrue();
    }

    [TestMethod]
    public void MatchesTheEssenceCaseInsensitively()
    {
        ImageDecodeSupport.CanDecode(" IMAGE/GIF ; foo=bar").Should().BeTrue();
        ImageDecodeSupport.CanDecode("image/x-unknown").Should().BeFalse();
        ImageDecodeSupport.CanDecode("").Should().BeFalse();
        ImageDecodeSupport.CanDecode("image/svg+xml").Should().BeFalse("SVG is not a raster codec format");
    }

    [TestMethod]
    public void EveryListedTypeIsDecodable()
    {
        ImageDecodeSupport.MimeTypes.Should().NotBeEmpty();
        ImageDecodeSupport.MimeTypes.Should().OnlyContain(type => ImageDecodeSupport.CanDecode(type));
    }

    [TestMethod]
    public void NativeFormatsMatchWhatTheHostDecodes()
    {
        AssertMatches("image/png", Fixture("dot.png"));
        AssertMatches("image/jpeg", Fixture("swatch.jpg"));
        AssertMatches("image/webp", Fixture("tile.webp"));
    }

    private static void AssertMatches(string type, byte[] sample)
    {
        bool decodes;
        try
        {
            NativeImageDecoder.Decode(sample).Dispose();
            decodes = true;
        }
        catch (ImageDecodeException)
        {
            decodes = false;
        }

        ImageDecodeSupport.CanDecode(type).Should().Be(decodes, type);
    }
}
