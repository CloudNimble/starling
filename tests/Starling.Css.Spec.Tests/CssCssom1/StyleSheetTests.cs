// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Cascade;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Rgb = Starling.Css.Values.CssColor;
using Starling.Dom;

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
        sheet.Rules.Should().ContainSingle();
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

        sheet.Rules[0]!.SelectorText = "p";
        ColorOf(p, sheet).Should().Be(Red);
        sheet.Rules[0]!.Style.SetProperty("color", "blue", null);
        ColorOf(p, sheet).Should().Be(Blue);
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-replacesync", section: "6.1.2")]
    [SpecFact]
    public void ReplaceSync_replaces_the_rules_of_a_constructed_sheet_without_imports()
    {
        var (doc, p) = Paragraph();
        var sheet = CssomStyleSheet.Construct(doc, disabled: false);

        sheet.ReplaceSync("@import url(x.css); p { color: green }");

        sheet.Rules.Should().ContainSingle();
        ColorOf(p, sheet).Should().Be(Green);
        Name(() => sheet.InsertRule("@import url(x.css);", 0)).Should().Be("SyntaxError");
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-cssstylesheet-replacesync", section: "6.1.2")]
    [SpecFact]
    public void ReplaceSync_on_a_sheet_that_was_not_constructed_throws_NotAllowedError()
    {
        var sheet = new CssomStyleSheet(CssParser.ParseStyleSheet("p { color: red }"));

        Name(() => sheet.ReplaceSync("p { color: blue }")).Should().Be("NotAllowedError");
        sheet.Rules.Should().ContainSingle();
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

    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics.html#the-link-element", section: "4.2.4")]
    [SpecFact]
    public void Removing_a_link_or_a_subtree_that_holds_one_invalidates_the_document()
    {
        var (doc, _) = Paragraph();
        var wrapper = doc.CreateElement("div");
        var nested = doc.CreateElement("link");
        nested.SetAttribute("rel", "stylesheet");
        wrapper.AppendChild(nested);
        var direct = doc.CreateElement("link");
        direct.SetAttribute("rel", "stylesheet");
        doc.DocumentElement!.AppendChild(wrapper);
        doc.DocumentElement.AppendChild(direct);

        var version = doc.StyleSheetVersion;
        doc.DocumentElement.RemoveChild(direct);
        doc.StyleSheetVersion.Should().BeGreaterThan(version);

        version = doc.StyleSheetVersion;
        doc.DocumentElement.RemoveChild(wrapper);
        doc.StyleSheetVersion.Should().BeGreaterThan(version, "the link inside the removed subtree leaves the document too");
    }

    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics.html#update-a-style-block", section: "4.2.6")]
    [SpecFact]
    public void Changing_the_media_attribute_of_a_style_or_link_element_invalidates_the_document()
    {
        var (doc, _) = Paragraph();
        var style = doc.CreateElement("style");
        var link = doc.CreateElement("link");
        doc.DocumentElement!.AppendChild(style);
        doc.DocumentElement.AppendChild(link);

        var version = doc.StyleSheetVersion;
        style.SetAttribute("media", "all");
        doc.StyleSheetVersion.Should().BeGreaterThan(version);

        version = doc.StyleSheetVersion;
        link.SetAttribute("media", "print");
        doc.StyleSheetVersion.Should().BeGreaterThan(version);
    }

    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#dom-documentorshadowroot-adoptedstylesheets", section: "6.1.4")]
    [SpecFact]
    public void Edits_to_an_adopted_or_style_element_sheet_invalidate_the_document()
    {
        var (doc, _) = Paragraph();
        var style = doc.CreateElement("style");
        style.AppendChild(doc.CreateTextNode("p { color: red }"));
        doc.DocumentElement!.AppendChild(style);
        var adopted = CssomStyleSheet.Construct(doc, disabled: false);

        var version = doc.StyleSheetVersion;
        doc.AdoptedStyleSheets = [adopted];
        doc.StyleSheetVersion.Should().BeGreaterThan(version);

        version = doc.StyleSheetVersion;
        var layout = doc.LayoutInvalidationVersion;
        adopted.InsertRule("p { color: blue }", 0);
        doc.StyleSheetVersion.Should().BeGreaterThan(version);
        doc.LayoutInvalidationVersion.Should().BeGreaterThan(layout);

        version = doc.StyleSheetVersion;
        style.Sheet!.DeleteRule(0);
        doc.StyleSheetVersion.Should().BeGreaterThan(version);
        style.Sheet.Should().BeSameAs(doc.StyleSheets[0], "the element keeps one sheet while its text is unchanged");
        style.Sheet!.Rules.Should().BeEmpty();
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
        var engine = new StyleEngine(includeUserAgentStyleSheet: false);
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
