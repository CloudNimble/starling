using AwesomeAssertions;
using Starling.Css.FontFace;
using Starling.Css.FontLoading;
using Starling.Css.Parser;
using Starling.Spec;

namespace Starling.Css.Tests;

[Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/")]

[TestClass]
public sealed class FontFaceParserTests
{
    [TestMethod]
    public void Parses_quoted_family_and_url_source()
    {
        var sheet = CssParser.ParseStyleSheet("""
            @font-face {
                font-family: "Open Sans";
                src: url("OpenSans.ttf") format("truetype");
            }
            """);

        var rules = FontFaceParser.ParseAll(sheet, Starling.Css.Media.MediaContext.Default).ToList();
        var rule = rules.Should().ContainSingle().Subject;
        rule.FamilyName.Should().Be("Open Sans");
        rule.Traits.Should().Be(FontFaceTraits.Default);
        rule.Sources.Should().ContainSingle()
            .Which.Should().BeOfType<UrlFontSource>()
            .Which.Url.Should().Be("OpenSans.ttf");
    }

    [TestMethod]
    public void Picks_up_weight_and_style_descriptors()
    {
        var sheet = CssParser.ParseStyleSheet("""
            @font-face {
                font-family: "Foo";
                src: url("foo-bold-italic.ttf");
                font-weight: 700;
                font-style: italic;
                font-stretch: condensed;
                font-display: swap;
            }
            """);

        var rule = FontFaceParser.ParseAll(sheet, Starling.Css.Media.MediaContext.Default).Should().ContainSingle().Subject;
        rule.Traits.Should().Be(new FontFaceTraits(FontRange.Single(700), FontRange.Single(75), FontFaceSlope.Italic));
        rule.Display.Should().Be(FontDisplay.Swap);
    }

    [TestMethod]
    public void Parses_multiple_src_entries_in_order()
    {
        var sheet = CssParser.ParseStyleSheet("""
            @font-face {
                font-family: "Foo";
                src: local("Foo Regular"), url("foo.ttf") format("truetype");
            }
            """);

        var rule = FontFaceParser.ParseAll(sheet, Starling.Css.Media.MediaContext.Default).Should().ContainSingle().Subject;
        rule.Sources.Should().HaveCount(2);
        rule.Sources[0].Should().BeOfType<LocalFontSource>().Which.Name.Should().Be("Foo Regular");
        rule.Sources[1].Should().BeOfType<UrlFontSource>().Which.Url.Should().Be("foo.ttf");
    }

    [TestMethod]
    public void Drops_rule_missing_family_or_src()
    {
        var sheet = CssParser.ParseStyleSheet("""
            @font-face { font-family: "Solo"; }
            @font-face { src: url("orphan.ttf"); }
            """);

        FontFaceParser.ParseAll(sheet, Starling.Css.Media.MediaContext.Default).Should().BeEmpty();
    }

    [TestMethod]
    public void Accepts_unquoted_multi_word_family_name()
    {
        var sheet = CssParser.ParseStyleSheet("""
            @font-face {
                font-family: Open Sans;
                src: url("open-sans.ttf");
            }
            """);

        var rule = FontFaceParser.ParseAll(sheet, Starling.Css.Media.MediaContext.Default).Should().ContainSingle().Subject;
        rule.FamilyName.Should().Be("Open Sans");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-face-src-parsing")]
    public void Legacy_variations_format_string_means_the_format_with_tech_variations()
    {
        var source = SingleUrlSource("""url(a.woff2) format("woff2-variations")""");

        source.Format.Should().Be(FontSourceFormat.Woff2);
        source.Technologies.Should().Be(FontSourceTechnologies.Variations);
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-face-src-parsing")]
    public void Format_keyword_and_tech_list_are_parsed()
    {
        var source = SingleUrlSource("url(a.otf) format(opentype) tech(variations, color-COLRv1)");

        source.Format.Should().Be(FontSourceFormat.OpenType);
        source.Technologies.Should().Be(FontSourceTechnologies.Variations | FontSourceTechnologies.ColorColrV1);
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-face-src-parsing")]
    public void Format_directly_after_url_is_parsed()
    {
        var source = SingleUrlSource("""url(a.woff2)format("woff2")""");

        source.Url.Should().Be("a.woff2");
        source.Format.Should().Be(FontSourceFormat.Woff2);
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-face-src-parsing")]
    public void Source_with_an_unknown_format_or_tech_is_dropped_and_the_others_stand()
    {
        var rule = SingleRule(
            """
            url(a.woff2) format("woff2 supports variations"),
            url(b.woff2) format("no-such-format"),
            url(c.woff2) tech(no-such-tech),
            url(d.woff2) format(woff2) junk,
            url(e.woff2) format("woff2")
            """);

        rule.Sources.Should().ContainSingle()
            .Which.Should().BeOfType<UrlFontSource>()
            .Which.Url.Should().Be("e.woff2");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#font-face-src-parsing")]
    public void Src_with_no_supported_source_leaves_the_earlier_src_in_place()
    {
        var sheet = CssParser.ParseStyleSheet(
            """
            @font-face {
                font-family: Foo;
                src: url(a.ttf);
                src: url(b.woff2) format("no-such-format");
            }
            """);

        var rule = FontFaceParser.ParseAll(sheet, Starling.Css.Media.MediaContext.Default).Should().ContainSingle().Subject;
        rule.Sources.Should().ContainSingle()
            .Which.Should().BeOfType<UrlFontSource>()
            .Which.Url.Should().Be("a.ttf");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#local-font-fallback")]
    public void Generic_family_keyword_is_not_a_local_face_name()
    {
        var rule = SingleRule("local(sans-serif), local(Arial), local(Helvetica Neue Bold)");

        rule.Sources.Should().HaveCount(2);
        rule.Sources[0].Should().BeOfType<LocalFontSource>().Which.Name.Should().Be("Arial");
        rule.Sources[1].Should().BeOfType<LocalFontSource>().Which.Name.Should().Be("Helvetica Neue Bold");
    }

    [SpecFact]
    [Spec("css-fonts-4", "https://drafts.csswg.org/css-fonts-4/", "#local-font-fallback")]
    public void Quoted_local_name_that_spells_a_generic_keyword_is_a_face_name()
    {
        var rule = SingleRule("""local("serif")""");

        rule.Sources.Should().ContainSingle()
            .Which.Should().BeOfType<LocalFontSource>()
            .Which.Name.Should().Be("serif");
    }

    private static UrlFontSource SingleUrlSource(string src)
        => SingleRule(src).Sources.Should().ContainSingle()
            .Which.Should().BeOfType<UrlFontSource>().Subject;

    private static FontFaceRule SingleRule(string src)
    {
        var sheet = CssParser.ParseStyleSheet($"@font-face {{ font-family: Foo; src: {src}; }}");
        return FontFaceParser.ParseAll(sheet, Starling.Css.Media.MediaContext.Default).Should().ContainSingle().Subject;
    }
}
