// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Text;
using Starling.Engine;

namespace Starling.PageLoadBench;

/// <summary>
/// Relays out a page of 250, 500, 1,000 and 2,000 direct <c>body</c> children through
/// <see cref="BrowserSession.RelayoutCurrent"/> and prints the mean time per relayout: at a new
/// viewport width, which lays out every box again, and after removing or inserting one child.
/// </summary>
internal static class RelayoutBench
{
    private const int Warmup = 3;
    private const int Passes = 10;

    public static async Task RunAsync(string dir)
    {
        foreach (var children in (int[])[250, 500, 1_000, 2_000])
        {
            await MeasureAsync(dir, children).ConfigureAwait(false);
        }
    }

    private static async Task MeasureAsync(string dir, int children)
    {
        var html = new StringBuilder("<!doctype html><body>");
        for (var i = 0; i < children; i++)
        {
            html.Append("<div>child ").Append(i).Append("</div>");
        }

        var path = Path.Combine(dir, $"relayout-{children}.html");
        await File.WriteAllTextAsync(path, html.Append("</body>").ToString()).ConfigureAwait(false);
        using var session = new BrowserSession();
        var narrow = new RenderOptions(new ViewportSize(800, 600));
        var wide = new RenderOptions(new ViewportSize(900, 600));
        var result = await session.NavigateInteractiveAsync(new Uri(path).AbsoluteUri, narrow).ConfigureAwait(false);
        if (!result.IsOk)
        {
            Console.WriteLine($"{children} children: {result.Error.Message}");
            return;
        }

        var page = result.Value;
        var flip = false;
        Time(children, "resize", () =>
        {
            flip = !flip;
            return flip ? wide : narrow;
        });
        Time(children, "remove one", () =>
        {
            var body = page.Document.Body!;
            var divs = body.ChildNodes.OfType<Starling.Dom.Element>().ToList();
            body.RemoveChild(divs[divs.Count / 2]);
            return narrow;
        });
        Time(children, "insert one", () =>
        {
            var body = page.Document.Body!;
            var div = page.Document.CreateElement("div");
            div.TextContent = "inserted";
            var divs = body.ChildNodes.OfType<Starling.Dom.Element>().ToList();
            body.InsertBefore(div, divs[divs.Count / 2]);
            return narrow;
        });
        Time(children, "replace half", () =>
        {
            var document = page.Document;
            var body = document.Body!;
            var divs = body.ChildNodes.OfType<Starling.Dom.Element>().ToList();
            for (var i = 0; i < divs.Count / 2; i++)
            {
                body.RemoveChild(divs[i]);
                var div = document.CreateElement("div");
                div.TextContent = "new";
                body.AppendChild(div);
                divs[^1].SetAttribute("data-n", i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            return narrow;
        });
        page.Dispose();

        void Time(int count, string action, Func<RenderOptions> change)
        {
            for (var i = 0; i < Warmup; i++)
            {
                Relayout(change());
            }

            var sw = Stopwatch.StartNew();
            for (var i = 0; i < Passes; i++)
            {
                Relayout(change());
            }

            Console.WriteLine($"{count} children {action}: {sw.Elapsed.TotalMilliseconds / Passes:F2} ms per relayout");
        }

        void Relayout(RenderOptions options)
        {
            var next = session.RelayoutCurrent(page, options);
            if (!ReferenceEquals(next, page))
            {
                page.Dispose();
                page = next;
            }
        }
    }
}
