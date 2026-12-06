// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;

namespace Starling.Common.Tests;

[TestClass]
public sealed class VectorImageBudgetTests
{
    [TestMethod]
    public void Each_cached_raster_is_charged_until_it_leaves_the_cache()
    {
        var budget = new PixelBudget(1024 * 1024);
        var image = new Square(budget);

        image.Rasterize(10, 10, 1);
        image.Rasterize(20, 20, 1);
        budget.UsedBytes.Should().Be((100 + 400) * 4);

        image.Rasterize(30, 30, 1);
        image.Rasterize(40, 40, 1);
        image.Rasterize(50, 50, 1);
        budget.UsedBytes.Should().Be((400 + 900 + 1600 + 2500) * 4, "the oldest of 5 rasters left the 4-entry cache");
    }

    [TestMethod]
    public void A_raster_that_does_not_fit_drops_the_older_rasters()
    {
        var budget = new PixelBudget(2500 * 4);
        var image = new Square(budget);

        image.Rasterize(30, 30, 1);
        image.Rasterize(20, 20, 1);
        image.Rasterize(40, 40, 1);

        budget.UsedBytes.Should().Be((400 + 1600) * 4, "the 30 x 30 raster made room for the 40 x 40 one");
    }

    [TestMethod]
    public void A_raster_larger_than_the_budget_is_drawn_but_not_kept()
    {
        var budget = new PixelBudget(1000 * 4);
        var image = new Square(budget);

        var raster = image.Rasterize(40, 40, 1);

        raster.Width.Should().Be(40);
        budget.UsedBytes.Should().Be(0);
    }

    [TestMethod]
    public void A_change_reaches_the_next_draw_and_leaves_a_kept_raster_as_it_was()
    {
        var image = new Shade(new PixelBudget(1024 * 1024));
        byte drawn;
        using (var first = image.Borrow(10, 10, 1))
        {
            drawn = first.Image.Pixels.Span[0];
        }

        var kept = image.Rasterize(20, 20, 1);

        image.Change(7);

        drawn.Should().Be(1);
        kept.Pixels.Span[0].Should().Be(1, "a caller that keeps a raster sees the pixels it was given");
        using var after = image.Borrow(10, 10, 1);
        after.Image.Pixels.Span[0].Should().Be(7);
        using var copied = image.Borrow(20, 20, 1);
        copied.Image.Pixels.Span[0].Should().Be(7);
    }

    [TestMethod]
    public void A_raster_read_during_a_change_keeps_its_pixels_until_the_read_ends()
    {
        var image = new Shade(new PixelBudget(1024 * 1024));
        using (image.Borrow(10, 10, 1))
        {
        }

        byte during;
        using (var reading = image.Borrow(10, 10, 1))
        {
            image.Change(7);
            during = reading.Image.Pixels.Span[0];
        }

        during.Should().Be(1);
        using var after = image.Borrow(10, 10, 1);
        after.Image.Pixels.Span[0].Should().Be(7);
    }

    // Fills every byte with its shade; a change fills the first row with the new one.
    private sealed class Shade(PixelBudget budget) : VectorImage(budget)
    {
        private byte _shade = 1;

        public override NaturalSize Natural => NaturalSize.Of(10, 10);

        public override long ByteSize => 400;

        public void Change(byte shade)
        {
            _shade = shade;
            RepaintRasters();
        }

        protected override void Render(Span<byte> rgba, int width, int height, float scale) => rgba.Fill(_shade);

        protected override bool RenderChange(Span<byte> rgba, int width, int height, float scale)
        {
            rgba[..(width * 4)].Fill(_shade);
            return true;
        }
    }

    private sealed class Square(PixelBudget budget) : VectorImage(budget)
    {
        public override NaturalSize Natural => NaturalSize.Of(10, 10);

        public override long ByteSize => 400;

        protected override void Render(Span<byte> rgba, int width, int height, float scale) => rgba.Fill(255);
    }
}
