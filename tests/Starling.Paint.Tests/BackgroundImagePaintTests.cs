using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Html;
using Starling.Layout;
using Starling.Layout.Text;
using Starling.Layout.Tree;
using Starling.Paint.DisplayList;
namespace Starling.Paint.Tests;

/// <summary>
/// CSS Backgrounds 3 §3 — paint-side wiring of <c>background-image</c>,
/// <c>background-position</c> and <c>background-size</c>. The McMaster-style
/// sprite-sheet pattern <c>background-image: url(sprite.png);
/// background-position: -60px</c> on a 60×60 box must paint the right slice
/// of the sprite.
/// </summary>
[TestClass]
public sealed class BackgroundImagePaintTests
{
    /// <summary>1320×60 stub: each of 22 sprite slots is 60×60.</summary>
    private static DecodedImage MakeSprite(int width = 1320, int height = 60)
        => DecodedImage.CreatePooled(width, height, span =>
        {
            // Distinct red channel value per 60px column so a wrong slice
            // would be visually distinguishable in golden tests.
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 4;
                    span[i] = (byte)((x / 60) * 11 % 256);
                    span[i + 1] = 0;
                    span[i + 2] = 0;
                    span[i + 3] = 255;
                }
            }
        });

    private sealed class StubResolver : IImageResolver
    {
        public string? Url { get; init; }
        public DecodedImage? Image { get; init; }

        public bool TryResolve(Starling.Dom.Element element, out ResolvedImage image)
        {
            image = default;
            return false;
        }

        public bool TryResolveUrl(string url, out DecodedImage image)
        {
            if (url == Url && Image is not null)
            {
                image = Image;
                return true;
            }
            image = null!;
            return false;
        }
    }

    private static (Starling.Layout.Box.BlockBox Root, Starling.Paint.DisplayList.DisplayList List, DecodedImage Sprite) Build(string html, IImageResolver resolver, Size viewport)
    {
        var document = HtmlParser.Parse(html);
        var style = new StyleEngine();
        var engine = new LayoutEngine(style, DefaultTextMeasurer.Instance, resolver);
        var root = engine.LayoutDocument(document, viewport);
        var list = new DisplayListBuilder().Build(root, styleOverride: null, images: resolver);
        return (root, list, (resolver as StubResolver)?.Image!);
    }

    [TestMethod]
    public void Background_image_with_negative_position_paints_the_second_slice()
    {
        using var sprite = MakeSprite();
        var resolver = new StubResolver { Url = "sprite.png", Image = sprite };

        // 60×60 box over a 1320×60 sprite: -60px shows the slot at x=60..120,
        // whose red channel is 11.
        var (_, list, _) = Build("""
            <body style="margin:0">
              <div style="width:60px; height:60px;
                          background-image: url(sprite.png);
                          background-position: -60px 0;
                          background-repeat: no-repeat"></div>
            </body>
            """, resolver, new Size(800, 600));
        using var bmp = Render(list, 100, 80);

        bmp.GetPixel(1, 1).Should().Be(((byte)11, (byte)0, (byte)0, (byte)255));
        bmp.GetPixel(58, 58).Should().Be(((byte)11, (byte)0, (byte)0, (byte)255));
        bmp.GetPixel(62, 30).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255), "the box clips the sprite");
    }

    [TestMethod]
    public void Background_image_position_zero_paints_top_left_slice()
    {
        using var sprite = MakeSprite();
        var resolver = new StubResolver { Url = "sprite.png", Image = sprite };

        var (_, list, _) = Build("""
            <body style="margin:0">
              <div style="width:60px; height:60px;
                          background-image: url(sprite.png);
                          background-position: 0 0"></div>
            </body>
            """, resolver, new Size(800, 600));
        using var bmp = Render(list, 100, 80);

        bmp.GetPixel(30, 30).Should().Be(((byte)0, (byte)0, (byte)0, (byte)255));
        bmp.GetPixel(62, 30).Should().Be(((byte)255, (byte)255, (byte)255, (byte)255), "the box clips the sprite");
    }

    [TestMethod]
    public void No_background_image_emits_no_background_layer_for_plain_box()
    {
        using var sprite = MakeSprite();
        var resolver = new StubResolver { Url = "sprite.png", Image = sprite };

        var (_, list, _) = Build("""
            <body style="margin:0">
              <div style="width:60px; height:60px"></div>
            </body>
            """, resolver, new Size(800, 600));

        list.Items.OfType<DrawBackgroundLayer>().Should().BeEmpty();
    }

    [TestMethod]
    public void Unresolved_url_does_not_emit_a_background_layer()
    {
        // Stub returns false for any url — DisplayListBuilder must skip the
        // background-image emission rather than throwing.
        var resolver = new StubResolver { Url = null, Image = null };

        var (_, list, _) = Build("""
            <body style="margin:0">
              <div style="width:60px; height:60px;
                          background-image: url(missing.png)"></div>
            </body>
            """, resolver, new Size(800, 600));

        list.Items.OfType<DrawBackgroundLayer>().Should().BeEmpty();
    }

    private static RenderedBitmap Render(Starling.Paint.DisplayList.DisplayList list, int width, int height)
    {
        using var backend = new Starling.Paint.Backend.ImageSharpBackend(FontResolver.Default, webFonts: null);
        return backend.Render(list, new Size(width, height));
    }
}
