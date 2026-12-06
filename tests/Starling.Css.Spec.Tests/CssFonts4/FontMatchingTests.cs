// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Text;
using Starling.Css.FontLoading;

namespace Starling.Css.Spec.Tests.CssFonts4;

/// <summary>
/// The font matching algorithm's style narrowing: width, then style, then
/// weight.
/// </summary>
[TestClass]
[Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-style-matching")]
public sealed class FontMatchingTests
{
    private sealed record Face(string Name, FontFaceTraits Traits) : IFontFaceCandidate;

    private static Face Weight(string name, float min, float? max = null) =>
        new(name, FontFaceTraits.Default with { Weight = new FontRange(min, max ?? min) });

    private static Face Slope(string name, FontFaceSlope slope) =>
        new(name, FontFaceTraits.Default with { Slope = slope });

    private static Face Oblique(string name, float min, float? max = null) =>
        Slope(name, FontFaceSlope.Oblique(new FontRange(min, max ?? min)));

    private static IEnumerable<string> Match(FontSelection request, params Face[] faces)
    {
        var list = faces.ToList();
        FontMatcher.Narrow(list, request);
        return list.Select(f => f.Name);
    }

    private static FontSelection Request(float weight = 400, float width = 100, FontStyleRequest style = default) =>
        new(weight, width, style);

    // ── font-weight ───────────────────────────────────────────────────────

    [SpecFact]
    [DataRow(300f, "w300")]
    [DataRow(400f, "w400")]
    [DataRow(500f, "w500")]
    [DataRow(600f, "w600")]
    [DataRow(700f, "w700")]
    public void Each_declared_weight_selects_its_own_face(float weight, string expected)
    {
        Match(Request(weight), Weight("w300", 300), Weight("w400", 400), Weight("w500", 500), Weight("w600", 600), Weight("w700", 700))
            .Should().Equal(expected);
    }

    [SpecFact]
    public void Weight_400_prefers_heavier_weights_up_to_500_first()
    {
        Match(Request(400), Weight("w300", 300), Weight("w500", 500), Weight("w600", 600)).Should().Equal("w500");
    }

    [SpecFact]
    public void Weight_between_400_and_500_then_prefers_lighter_weights_descending()
    {
        Match(Request(450), Weight("w300", 300), Weight("w400", 400), Weight("w600", 600)).Should().Equal("w400");
        Match(Request(500), Weight("w300", 300), Weight("w400", 400), Weight("w600", 600)).Should().Equal("w400");
    }

    [SpecFact]
    public void Weight_between_400_and_500_uses_heavier_than_500_last()
    {
        Match(Request(400), Weight("w600", 600), Weight("w900", 900)).Should().Equal("w600");
    }

    [SpecFact]
    public void Weight_below_400_searches_lighter_weights_first()
    {
        Match(Request(300), Weight("w100", 100), Weight("w400", 400)).Should().Equal("w100");
        Match(Request(300), Weight("w400", 400), Weight("w500", 500)).Should().Equal("w400");
    }

    [SpecFact]
    public void Weight_above_500_searches_heavier_weights_first()
    {
        Match(Request(600), Weight("w500", 500), Weight("w700", 700)).Should().Equal("w700");
        Match(Request(600), Weight("w300", 300), Weight("w500", 500)).Should().Equal("w500");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-weight-desc")]
    public void Variable_face_whose_range_contains_the_weight_wins_over_a_nearby_static_face()
    {
        Match(Request(650), Weight("static700", 700), Weight("variable", 100, 900)).Should().Equal("variable");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-weight-desc")]
    public void Variable_range_is_ranked_by_its_closest_weight()
    {
        Match(Request(400), Weight("light", 100, 300), Weight("bold", 600, 900)).Should().Equal("light");
        Match(Request(800), Weight("light", 100, 300), Weight("medium", 400, 600)).Should().Equal("medium");
    }

    // ── font-stretch ──────────────────────────────────────────────────────

    [SpecFact]
    public void Narrow_width_request_prefers_narrower_widths()
    {
        var condensed = new Face("50", FontFaceTraits.Default with { Width = FontRange.Single(50) });
        var normal = new Face("100", FontFaceTraits.Default);
        var expanded = new Face("150", FontFaceTraits.Default with { Width = FontRange.Single(150) });

        Match(Request(width: 75), condensed, normal).Should().Equal("50");
        Match(Request(width: 125), normal, expanded).Should().Equal("150");
        Match(Request(width: 100), condensed, expanded).Should().Equal("50");
    }

    [SpecFact]
    public void Width_is_matched_before_weight()
    {
        var condensedBold = new Face("condensed-700", new FontFaceTraits(FontRange.Single(700), FontRange.Single(75), FontFaceSlope.Upright));
        var normalRegular = new Face("normal-400", FontFaceTraits.Default);

        Match(Request(700), condensedBold, normalRegular).Should().Equal("normal-400");
    }

    // ── font-style ────────────────────────────────────────────────────────

    [SpecFact]
    public void Style_is_matched_before_weight()
    {
        var italic400 = new Face("italic-400", FontFaceTraits.Default with { Slope = FontFaceSlope.Italic });
        var normal700 = Weight("normal-700", 700);

        Match(Request(700, style: FontStyleRequest.Italic), italic400, normal700).Should().Equal("italic-400");
    }

    [SpecFact]
    public void Italic_request_falls_back_to_oblique_then_upright()
    {
        Match(Request(style: FontStyleRequest.Italic), Slope("normal", FontFaceSlope.Upright), Oblique("oblique10", 10))
            .Should().Equal("oblique10");
        Match(Request(style: FontStyleRequest.Italic), Slope("normal", FontFaceSlope.Upright), Oblique("back", -10))
            .Should().Equal("normal");
        Match(Request(style: FontStyleRequest.Italic), Oblique("oblique5", 5), Oblique("oblique20", 20))
            .Should().Equal("oblique20");
    }

    [SpecFact]
    public void Large_oblique_request_prefers_steeper_angles_then_shallower_then_italic()
    {
        Match(Request(style: FontStyleRequest.Oblique(20)), Slope("italic", FontFaceSlope.Italic), Oblique("small", 5, 10), Oblique("steep", 30))
            .Should().Equal("steep");
        Match(Request(style: FontStyleRequest.Oblique(20)), Slope("italic", FontFaceSlope.Italic), Oblique("small", 5, 10))
            .Should().Equal("small");
        Match(Request(style: FontStyleRequest.Oblique(20)), Slope("italic", FontFaceSlope.Italic), Slope("normal", FontFaceSlope.Upright))
            .Should().Equal("italic");
        Match(Request(style: FontStyleRequest.Oblique(20)), Oblique("range", 0, 30), Oblique("steep", 40))
            .Should().Equal("range");
    }

    [SpecFact]
    public void Small_oblique_request_prefers_shallower_angles_first()
    {
        Match(Request(style: FontStyleRequest.Oblique(5)), Oblique("two", 2), Oblique("thirty", 30)).Should().Equal("two");
    }

    [SpecFact]
    public void Negative_oblique_request_mirrors_the_positive_search()
    {
        Match(Request(style: FontStyleRequest.Oblique(-20)), Oblique("forward", 30), Oblique("back", -30))
            .Should().Equal("back");
    }

    [SpecFact]
    public void Normal_request_prefers_upright_then_oblique_then_italic()
    {
        Match(Request(), Slope("italic", FontFaceSlope.Italic), Oblique("oblique", 10), Slope("normal", FontFaceSlope.Upright))
            .Should().Equal("normal");
        Match(Request(), Slope("italic", FontFaceSlope.Italic), Oblique("oblique", 10)).Should().Equal("oblique");
        Match(Request(), Slope("italic", FontFaceSlope.Italic), Oblique("back", -10)).Should().Equal("italic");
    }

    // ── composite faces ───────────────────────────────────────────────────

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#composite-face")]
    public void Faces_with_identical_descriptors_stay_selected_together()
    {
        Match(Request(), Weight("latin", 400), Weight("cyrillic", 400), Weight("bold", 700)).Should().Equal("latin", "cyrillic");
    }

    // ── synthesis ─────────────────────────────────────────────────────────

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-synthesis-weight")]
    [DataRow(400f, 400f, 700f, true)]
    [DataRow(500f, 500f, 600f, true)]
    [DataRow(600f, 600f, 700f, false)]
    [DataRow(100f, 900f, 700f, false)]
    [DataRow(400f, 400f, 500f, false)]
    public void Bold_is_synthesized_only_when_a_bold_request_finds_no_bold_weight(float min, float max, float requested, bool expected)
    {
        var face = FontFaceTraits.Default with { Weight = new FontRange(min, max) };

        FontMatcher.NeedsSyntheticBold(face, Request(requested)).Should().Be(expected);
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-synthesis-style")]
    public void Oblique_is_synthesized_for_an_upright_face_only()
    {
        FontMatcher.NeedsSyntheticOblique(FontFaceTraits.Default, Request(style: FontStyleRequest.Italic)).Should().BeTrue();
        FontMatcher.NeedsSyntheticOblique(FontFaceTraits.Default with { Slope = FontFaceSlope.Italic }, Request(style: FontStyleRequest.Italic)).Should().BeFalse();
        FontMatcher.NeedsSyntheticOblique(FontFaceTraits.Default, Request()).Should().BeFalse();
    }
}
