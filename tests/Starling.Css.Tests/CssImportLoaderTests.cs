// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using AwesomeAssertions;
using Starling.Css.Cssom;
using Starling.Css.Parser;
using Starling.Spec;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Css.Tests;

/// <summary>The <c>@import</c> tree of a sheet loads within its limits and
/// takes effect at the import's position.</summary>
[TestClass]
public sealed class CssImportLoaderTests
{
    private const string Import = "https://drafts.csswg.org/css-cascade-5/#at-import";
    private const string ImportRule = "https://drafts.csswg.org/cssom/#the-cssimportrule-interface";
    private const string Base = "https://a.test/";

    private sealed class Sheets : IStyleSheetImportFetcher
    {
        private readonly Dictionary<string, string> _css = [];

        public ConcurrentBag<string> Fetched { get; } = [];

        public HashSet<string> Opaque { get; } = [];

        public string this[string path]
        {
            set => _css[Base + path] = value;
        }

        public Task<ImportedStyleSheet?> FetchAsync(StarlingUrl url, StarlingUrl referrer, CancellationToken ct)
        {
            Fetched.Add(url.ToString());
            return Task.FromResult(_css.TryGetValue(url.ToString(), out var css)
                ? new ImportedStyleSheet(url, CssParser.ParseStyleSheet(css), CorsSameOrigin: !Opaque.Contains(url.ToString()))
                : null);
        }
    }

    private static async Task<CssomStyleSheet> LoadAsync(Sheets sheets, string css)
    {
        var parsed = CssParser.ParseStyleSheet(css);
        var sheet = new CssomStyleSheet(parsed);
        var loaded = await new CssImportLoader(sheets).LoadAsync(parsed, UrlParser.Parse(Base + "top.css").Value, CancellationToken.None);
        CssImportLoader.Attach(sheet, loaded);
        return sheet;
    }

    private static CssomImportRule FirstImport(CssomStyleSheet sheet) => sheet.CssRules.Rules.OfType<CssomImportRule>().First();

    [SpecFact]
    [Spec("cssom-1", ImportRule, "6.4.5")]
    public async Task An_imported_sheet_links_to_its_rule_and_parent()
    {
        var sheets = new Sheets { ["a.css"] = "@import 'b.css'; p { color: red }", ["b.css"] = "q { color: blue }" };

        var top = await LoadAsync(sheets, "@import url(a.css) layer(x) supports(display: grid) screen; div { color: green }");

        var rule = FirstImport(top);
        var a = rule.StyleSheet!;
        a.Href.Should().Be(Base + "a.css");
        a.OwnerRule.Should().BeSameAs(rule);
        a.ParentStyleSheet.Should().BeSameAs(top);
        a.OwnerNode.Should().BeNull();
        a.Media.Should().BeSameAs(rule.Media);
        a.Media.MediaText.Should().Be("screen");
        rule.LayerName.Should().Be("x");
        rule.SupportsText.Should().Be("display: grid");
        var b = FirstImport(a).StyleSheet!;
        b.ParentStyleSheet.Should().BeSameAs(a);
        b.CssRules.Length.Should().Be(1);
    }

    [SpecFact]
    [Spec("css-cascade-5", Import, "6.4")]
    public async Task Imported_rules_sit_at_the_import_wrapped_in_its_conditions()
    {
        var sheets = new Sheets { ["a.css"] = "p { color: red }" };

        var top = await LoadAsync(sheets, "@import url(a.css) layer(x) supports(display: grid) screen; div { color: green }");

        var media = top.CascadeSheet.Rules[0].Should().BeOfType<AtRule>().Subject;
        media.Name.Should().Be("media");
        var supports = media.Rules.Single().Should().BeOfType<AtRule>().Subject;
        supports.Name.Should().Be("supports");
        var layer = supports.Rules.Single().Should().BeOfType<AtRule>().Subject;
        layer.Name.Should().Be("layer");
        layer.Rules.Single().Should().BeOfType<StyleRule>();
        top.CascadeSheet.Rules[1].Should().BeOfType<StyleRule>();
    }

    [SpecFact]
    [Spec("css-cascade-5", Import, "6.4")]
    public async Task An_edit_to_an_imported_sheet_reaches_the_cascade_of_its_parent()
    {
        var sheets = new Sheets { ["a.css"] = "p { color: red }" };
        var top = await LoadAsync(sheets, "@import 'a.css';");
        var before = top.CascadeSheet;

        FirstImport(top).StyleSheet!.InsertRule("q { color: blue }", 1);

        top.CascadeSheet.Should().NotBeSameAs(before);
        top.CascadeSheet.Rules.Single().Should().BeOfType<AtRule>().Which.Rules.Should().HaveCount(2);
    }

    [SpecFact]
    [Spec("css-cascade-5", Import, "6.4")]
    public async Task An_import_after_another_rule_is_not_fetched()
    {
        var sheets = new Sheets { ["a.css"] = "p { color: red }" };

        var top = await LoadAsync(sheets, "@layer x; p { color: blue } @import 'a.css';");

        sheets.Fetched.Should().BeEmpty();
        top.CascadeSheet.Rules.OfType<AtRule>().Should().NotContain(r => r.Name == "media");
    }

    [SpecFact]
    [Spec("css-cascade-5", Import, "6.4")]
    [DataRow("self")]
    [DataRow("pair")]
    public async Task A_cycle_is_ignored(string shape)
    {
        var sheets = new Sheets();
        if (shape == "self")
        {
            sheets["top.css"] = "@import 'top.css';";
        }
        else
        {
            sheets["a.css"] = "@import 'b.css'; p { color: red }";
            sheets["b.css"] = "@import 'a.css'; q { color: blue }";
        }

        var top = await LoadAsync(sheets, shape == "self" ? "@import 'top.css';" : "@import 'a.css';");

        if (shape == "self")
        {
            FirstImport(top).StyleSheet.Should().BeNull();
            sheets.Fetched.Should().BeEmpty();
        }
        else
        {
            var b = FirstImport(FirstImport(top).StyleSheet!).StyleSheet!;
            FirstImport(b).StyleSheet.Should().BeNull();
            sheets.Fetched.Should().BeEquivalentTo(Base + "a.css", Base + "b.css");
        }
    }

    [SpecFact]
    [Spec("css-cascade-5", Import, "6.4")]
    public async Task A_chain_deeper_than_the_cap_stops_at_the_cap()
    {
        var sheets = new Sheets();
        for (var i = 0; i < CssImportLoader.MaxDepth + 10; i++)
        {
            sheets[$"s{i}.css"] = $"@import 's{i + 1}.css';";
        }

        var top = await LoadAsync(sheets, "@import 's0.css';");

        var depth = 0;
        for (var sheet = top; FirstImport(sheet).StyleSheet is { } child; sheet = child)
        {
            depth++;
        }

        depth.Should().Be(CssImportLoader.MaxDepth);
        sheets.Fetched.Should().HaveCount(CssImportLoader.MaxDepth);
    }

    [SpecFact]
    [Spec("css-cascade-5", Import, "6.4")]
    public async Task Ten_thousand_imports_fetch_at_most_the_sheet_cap()
    {
        var sheets = new Sheets();
        var css = new System.Text.StringBuilder();
        for (var i = 0; i < 10_000; i++)
        {
            sheets[$"i{i}.css"] = "p { color: red }";
            css.Append($"@import 'i{i}.css';");
        }

        var top = await LoadAsync(sheets, css.ToString());

        sheets.Fetched.Should().HaveCount(CssImportLoader.MaxSheets);
        top.CssRules.Rules.OfType<CssomImportRule>().Count(r => r.StyleSheet is not null).Should().Be(CssImportLoader.MaxSheets);
    }

    [SpecFact]
    [Spec("cssom-1", "https://drafts.csswg.org/cssom/#concept-css-style-sheet-origin-clean-flag", "6.1")]
    public async Task A_sheet_under_a_cross_origin_sheet_is_not_origin_clean()
    {
        var sheets = new Sheets { ["a.css"] = "@import 'b.css';", ["b.css"] = "q { color: blue }" };
        sheets.Opaque.Add(Base + "a.css");

        var top = await LoadAsync(sheets, "@import url(a.css);");

        var imported = CssImportLoader.ImportRules([top]).Select(static pair => pair.Rule.StyleSheet!).ToList();
        imported.Select(static s => $"{s.Href![Base.Length..]}:{s.OriginClean}").Should().Equal("a.css:False", "b.css:False");
    }
}
