using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Box;
using Starling.Layout.Incremental;
using Starling.Layout.Text;
using Starling.Layout.Verification;
using Starling.Css.PropertiesValues;

namespace Starling.Layout.Tests.Incremental;

/// <summary>
/// The animations page roots its content under a <c>display:flex</c> body, so
/// <c>main</c> is a flex item with an auto cross-size. A deep text change
/// reaches that flex root, and the incremental relayout replays cached heights
/// for clean siblings. These tests pin that the replayed geometry matches a
/// full rebuild. <c>IncrementalFlexRootBench</c> owns the measurement-count
/// guard.
/// </summary>
[TestClass]
public sealed class IncrementalFlexMeasureTests
{
    private static readonly Size Viewport = new(1024, 768);

    // A flex-rooted page: body is a flex container, main is its single flex
    // item, and the page has several text-heavy sibling sections plus one deep
    // "status" line that a per-frame script rewrites.
    private const string Html = """
        <body>
          <main id=page>
            <header><h1>Animations showcase headline text</h1>
              <p>A paragraph of intro copy that wraps across a couple of lines here.</p></header>
            <section><h2>Section one title</h2>
              <p>Section one body copy that also wraps onto more than a single line.</p></section>
            <section><h2>Section two title</h2>
              <p>Section two body copy that also wraps onto more than a single line.</p></section>
            <section><h2>Section three title</h2>
              <p>Section three body copy that also wraps onto more than a single line.</p></section>
            <div class=waapi><p id=status>idle 0 ms</p></div>
            <footer>Rendered by the layout engine.</footer>
          </main>
        </body>
        """;

    private const string Css = """
        body { display: flex; justify-content: center; }
        #page { width: 100%; max-width: 880px; }
        """;

    [TestMethod]
    public void Deep_text_change_under_flex_root_matches_full_rebuild()
    {
        var doc = HtmlParser.Parse(Html);
        doc.RecordLayoutMutations = true;
        var style = new StyleEngine(new CustomPropertyRegistry());
        style.AddStyleSheet(CssParser.ParseStyleSheet(Css));
        var session = new LayoutSession(style, loggerFactory: NullLoggerFactory.Instance);

        session.Layout(doc, Viewport, DefaultTextMeasurer.Instance, nowMs: null);

        var status = (Starling.Dom.Text)doc.GetElementById("status")!.FirstChild!;
        for (var i = 0; i < 5; i++)
        {
            status.Data = $"running {i * 16} ms";
            var incremental = session.Layout(doc, Viewport, DefaultTextMeasurer.Instance, nowMs: null);

            var reference = FullRebuild(doc, Css);
            LayoutVerifier.FindFirstDivergence(incremental, reference).Should().BeNull(
                $"the cheap (height-reuse) relayout must match a full rebuild on frame {i}");
        }
    }

    private static BlockBox FullRebuild(Document doc, string css)
    {
        var style = new StyleEngine(new CustomPropertyRegistry());
        style.AddStyleSheet(CssParser.ParseStyleSheet(css));
        return new LayoutEngine(style).LayoutDocument(doc, Viewport);
    }
}
