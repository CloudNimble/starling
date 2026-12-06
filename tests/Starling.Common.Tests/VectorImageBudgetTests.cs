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

    private sealed class Square(PixelBudget budget) : VectorImage(budget)
    {
        public override NaturalSize Natural => NaturalSize.Of(10, 10);

        public override long ByteSize => 400;

        protected override void Render(Span<byte> rgba, int width, int height, float scale) => rgba.Fill(255);
    }
}
