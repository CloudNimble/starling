// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Text;
using Starling.Engine;

namespace Starling.PageLoadBench;

/// <summary>
/// Moves the hover and clicks on a list page of 1,000 and 10,000 items through a <see cref="PageSession"/>,
/// rendering a frame after each input as a browser would, and prints the mean time and allocation per input.
/// A click on an item toggles a class on it; a click on the fixed button toggles a class on <c>body</c>.
/// <c>frame only</c> renders without input, which is the share of each input spent painting.
/// </summary>
internal static class InteractionFrameBench
{
    private const int Warmup = 10;
    private const int Inputs = 40;

    public static async Task RunAsync(string dir)
    {
        foreach (var items in (int[])[1_000, 10_000])
        {
            await MeasureAsync(dir, items).ConfigureAwait(false);
        }
    }

    private static string Page(int items)
    {
        var html = new StringBuilder("""
            <!doctype html><style>
            body { margin: 0; font: 16px/20px sans-serif } body.dark { background-color: #222 }
            ul { margin: 0; padding: 0 } li { display: block; height: 20px; color: rgb(1, 2, 3) }
            li:hover { background-color: #eef; color: blue } li.on { font-weight: bold } li.on > span { color: red }
            #b { position: fixed; top: 0; right: 0; width: 80px; height: 30px }
            </style><body><button id=b>dark</button><ul>
            """);
        for (var i = 0; i < items; i++)
        {
            html.Append("<li>item ").Append(i).Append(" <span>detail</span></li>");
        }

        return html.Append("""
            </ul><script>
            document.querySelector('ul').addEventListener('click', e => e.target.closest('li').classList.toggle('on'));
            document.getElementById('b').addEventListener('click', () => document.body.classList.toggle('dark'));
            </script>
            """).ToString();
    }

    private static async Task MeasureAsync(string dir, int items)
    {
        var name = $"{items} items";
        var path = Path.Combine(dir, $"interaction-{items}.html");
        await File.WriteAllTextAsync(path, Page(items)).ConfigureAwait(false);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(1024, 768)));
        var result = await session.NavigateAsync(new Uri(path).AbsoluteUri).ConfigureAwait(false);
        if (!result.IsOk)
        {
            Console.WriteLine($"{name}: {result.Error.Message}");
            return;
        }

        (await session.RenderAsync().ConfigureAwait(false)).Dispose();
        var flip = false;
        await TimeAsync(session, name, "hover", () =>
        {
            flip = !flip;
            return session.MoveAsync(5, flip ? 50 : 90);
        }).ConfigureAwait(false);
        await TimeAsync(session, name, "item class", () => session.ClickAsync(5, 130)).ConfigureAwait(false);
        await TimeAsync(session, name, "body class", () => session.ClickAsync(1000, 10)).ConfigureAwait(false);
        await TimeAsync(session, name, "frame only", () => Task.CompletedTask).ConfigureAwait(false);
    }

    private static async Task TimeAsync(PageSession session, string name, string action, Func<Task> input)
    {
        for (var i = 0; i < Warmup; i++)
        {
            await input().ConfigureAwait(false);
            (await session.RenderAsync().ConfigureAwait(false)).Dispose();
        }

        GC.Collect();
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < Inputs; i++)
        {
            await input().ConfigureAwait(false);
            (await session.RenderAsync().ConfigureAwait(false)).Dispose();
        }

        var ms = sw.Elapsed.TotalMilliseconds / Inputs;
        var bytes = (GC.GetTotalAllocatedBytes(precise: true) - allocated) / Inputs;
        Console.WriteLine($"{name} {action}: {ms:F2} ms and {bytes / 1024d / 1024d:F2} MB per input, with a frame");
    }
}
