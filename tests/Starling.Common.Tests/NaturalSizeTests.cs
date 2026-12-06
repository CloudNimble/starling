// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Spec;

namespace Starling.Common.Tests;

[TestClass]
public sealed class NaturalSizeTests
{
    private const string DefaultSizing = "https://www.w3.org/TR/css-images-3/#default-sizing";

    [SpecFact]
    [Spec("css-images-3", DefaultSizing, "5.2")]
    public void An_image_with_a_natural_size_keeps_it()
        => NaturalSize.Of(40, 25).Concrete(300, 150).Should().Be((40d, 25d));

    [SpecFact]
    [Spec("css-images-3", DefaultSizing, "5.2")]
    public void A_ratio_alone_fits_the_default_object_size()
    {
        NaturalSize.Partial(null, null, 1).Concrete(300, 150).Should().Be((150d, 150d));
        NaturalSize.Partial(null, null, 4).Concrete(300, 150).Should().Be((300d, 75d));
    }

    [SpecFact]
    [Spec("css-images-3", DefaultSizing, "5.2")]
    public void One_natural_dimension_takes_the_other_from_the_ratio_or_the_default()
    {
        NaturalSize.Partial(60, null, 2).Concrete(300, 150).Should().Be((60d, 30d));
        NaturalSize.Partial(null, 60, null).Concrete(300, 150).Should().Be((300d, 60d));
    }

    [SpecFact]
    [Spec("css-images-3", DefaultSizing, "5.2")]
    public void An_image_with_no_natural_dimensions_fills_the_default_object_size()
        => NaturalSize.Partial(null, null, null).Concrete(300, 150).Should().Be((300d, 150d));

    [TestMethod]
    public void Invalid_dimensions_count_as_missing()
        => NaturalSize.Partial(-5, double.NaN, -1).Should().Be(NaturalSize.Partial(null, null, null));

    [SpecFact]
    [Spec("css-images-3", "https://www.w3.org/TR/css-images-3/#natural-dimensions", "5.1")]
    public void A_zero_dimension_is_a_natural_size_without_a_ratio()
    {
        NaturalSize.Partial(0, null, null).Concrete(300, 150).Should().Be((0d, 150d));
        NaturalSize.Partial(0, null, 3).Concrete(300, 150).Should().Be((0d, 0d));
        NaturalSize.Partial(0, 20, null).Ratio.Should().BeNull();
    }
}
