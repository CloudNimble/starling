// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Rgb = Starling.Css.Values.CssColor;
using Starling.Dom;
using Starling.Css.PropertiesValues;

namespace Starling.Css.Spec.Tests.CssCssom1;

/// <summary>
/// The <c>CSSStyleSheet</c> interface of <see href="https://drafts.csswg.org/cssom/">CSSOM</see>
/// §6.1, exercised through <see cref="CssomStyleSheet"/>, and the cascade form
/// of a sheet that the style engine reads.
/// </summary>
[TestClass]
[Spec("cssom-1", "https://drafts.csswg.org/cssom/", section: "6.1")]
public sealed class StyleSheetTests
{
    private static readonly Rgb Red = new(255, 0, 0);
    private static readonly Rgb Green = new(0, 128, 0);
    private static readonly Rgb Blue = new(0, 0, 255);

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-insertrule", section: "6.1.2")]
    [SpecFact]
    public void InsertRule_rejects_an_unparsable_rule_and_an_index_past_the_end()
    {
        var sheet = new CssomStyleSheet(CssParser.ParseStyleSheet("p { color: red }"));

        Name(() => sheet.InsertRule("p", 0)).Should().Be("SyntaxError");
        Name(() => sheet.InsertRule("p { } q { }", 0)).Should().Be("SyntaxError");
        Name(() => sheet.InsertRule(":nth-child(+ n) { }", 0)).Should().Be("SyntaxError");
        Name(() => sheet.InsertRule("q { }", 2)).Should().Be("IndexSizeError");
        sheet.CssRules.Rules.Should().ContainSingle();
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-insertrule", section: "6.1.2")]
    [SpecFact]
    public void InsertRule_and_deleteRule_change_the_cascade_of_the_same_sheet()
    {
        var (doc, p) = Paragraph();
        var sheet = new CssomStyleSheet(CssParser.ParseStyleSheet("p { color: red }"));

        sheet.InsertRule("p { color: blue }", 1).Should().Be(1);
        ColorOf(p, sheet).Should().Be(Blue, "the inserted rule comes later in the sheet");
        sheet.InsertRule("p { color: green }", 0);
        ColorOf(p, sheet).Should().Be(Blue, "a rule inserted at index 0 comes first");
        sheet.DeleteRule(2);
        ColorOf(p, sheet).Should().Be(Red);
        Name(() => sheet.DeleteRule(2)).Should().Be("IndexSizeError");
        GC.KeepAlive(doc);
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-cssstyledeclaration-setproperty", section: "6.6.1")]
    [SpecFact]
    public void Rule_style_and_selector_edits_reach_the_cascade()
    {
        var (_, p) = Paragraph();
        var sheet = new CssomStyleSheet(CssParser.ParseStyleSheet("q { color: red }"));

        ((CssomStyleRule)sheet.CssRules.Item(0)!).SelectorText = "p";
        ColorOf(p, sheet).Should().Be(Red);
        ((CssomStyleRule)sheet.CssRules.Item(0)!).Style.SetProperty("color", "blue", null);
        ColorOf(p, sheet).Should().Be(Blue);
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-replacesync", section: "6.1.2")]
    [SpecFact]
    public void ReplaceSync_replaces_the_rules_of_a_constructed_sheet_without_imports()
    {
        var (doc, p) = Paragraph();
        var sheet = CssomStyleSheet.Construct(doc, disabled: false);

        sheet.ReplaceSync("@import url(x.css); p { color: green }");

        sheet.CssRules.Rules.Should().ContainSingle();
        ColorOf(p, sheet).Should().Be(Green);
        Name(() => sheet.InsertRule("@import url(x.css);", 0)).Should().Be("SyntaxError");
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-replacesync", section: "6.1.2")]
    [SpecFact]
    public void ReplaceSync_on_a_sheet_that_was_not_constructed_throws_NotAllowedError()
    {
        var sheet = new CssomStyleSheet(CssParser.ParseStyleSheet("p { color: red }"));

        Name(() => sheet.ReplaceSync("p { color: blue }")).Should().Be("NotAllowedError");
        sheet.CssRules.Rules.Should().ContainSingle();
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-documentorshadowroot-adoptedstylesheets", section: "6.1.4")]
    [SpecFact]
    public void Adopting_accepts_only_sheets_constructed_for_the_same_document()
    {
        var (doc, _) = Paragraph();
        var own = CssomStyleSheet.Construct(doc, disabled: false);
        var foreign = CssomStyleSheet.Construct(new Document(), disabled: false);
        var element = new CssomStyleSheet(CssParser.ParseStyleSheet(""));

        doc.AdoptedStyleSheets = [own];
        Name(() => doc.AdoptedStyleSheets = [own, foreign]).Should().Be("NotAllowedError");
        Name(() => doc.AdoptedStyleSheets = [element]).Should().Be("NotAllowedError");
        doc.AdoptedStyleSheets.Should().Equal(own);
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-linkstyle-sheet", section: "6.2")]
    [SpecFact]
    public void A_style_element_keeps_its_sheet_and_its_CSSOM_edits_while_its_text_is_unchanged()
    {
        var (doc, p) = Paragraph();
        var style = doc.CreateElement("style");
        style.AppendChild(doc.CreateTextNode("p { color: red } p { color: blue }"));
        doc.DocumentElement!.AppendChild(style);

        style.Sheet!.DeleteRule(1);

        style.Sheet.Should().BeSameAs(doc.StyleSheets[0]);
        ColorOf(p, style.Sheet!).Should().Be(Red, "the deleted rule stays deleted on the next read");
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#the-cssgroupingrule-interface", section: "6.4.4")]
    [SpecFact]
    public void Nested_grouping_rules_keep_their_identity_and_their_edits_reach_the_cascade()
    {
        var (_, p) = Paragraph();
        var sheet = new CssomStyleSheet(CssParser.ParseStyleSheet(
            "@supports (display: grid) { @media all { p { color: red } } } @font-face { font-family: x } p { color: red }"));
        var supports = (CssomGroupingRule)sheet.CssRules.Item(0)!;
        var media = (CssomGroupingRule)supports.CssRules.Item(0)!;
        var rules = sheet.CssRules;
        var style = (CssomStyleRule)rules.Item(2)!;

        sheet.InsertRule("@font-face { font-family: y }", 0);
        sheet.InsertRule("p { color: red }", 0);

        sheet.CssRules.Item(2).Should().BeSameAs(supports);
        sheet.CssRules.Item(3).Should().BeOfType<CssomFontFaceRule>("an inserted rule shifts the later ones");
        rules.Length.Should().Be(5, "the rule list is live");
        rules.Item(4).Should().BeSameAs(style);
        supports.CssRules.Item(0).Should().BeSameAs(media);
        sheet.DeleteRule(4);
        media.InsertRule("p { color: blue }", 1);
        ColorOf(p, sheet).Should().Be(Blue, "the edit inside the nested @media rule reaches the cascade");
        media.DeleteRule(1);
        style.Style.SetProperty("color", "green", null);
        ColorOf(p, sheet).Should().Be(Red, "the deleted style rule no longer reaches the cascade");
    }

    private static (Document Document, Element Paragraph) Paragraph()
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var p = doc.CreateElement("p");
        doc.AppendChild(html);
        html.AppendChild(p);
        return (doc, p);
    }

    private static Rgb ColorOf(Element element, CssomStyleSheet sheet)
    {
        var engine = new StyleEngine(new CustomPropertyRegistry(), includeUserAgentStyleSheet: false);
        engine.AddStyleSheet(sheet.CascadeSheet);
        return engine.Compute(element).GetColor(PropertyId.Color);
    }

    private static string Name(Action action)
    {
        try
        {
            action();
        }
        catch (DomException ex)
        {
            return ex.Name;
        }

        return "no exception";
    }
}
