// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Globalization;
using Starling.Engine;
using Starling.JsEngineBench;
using Starling.Net;

namespace Starling.PageLoadBench;

/// <summary>
/// Loads pages that carry generated bundles from <c>file:</c> URLs and prints
/// the time to first paint and to the end of the load in milliseconds, and the
/// bytes allocated and the garbage collection pause of each load.
/// Usage: <c>[page] [characters] [passes]</c>. Page is <c>plain</c> (no script),
/// <c>blocking</c>, <c>defer</c>, <c>module</c>, <c>three</c>, <c>fresh</c>,
/// <c>small</c> or <c>all</c>. <c>fresh</c> and <c>small</c> give each pass a
/// script text that no earlier pass loaded, so no pass finds its syntax tree
/// in the process's parsed-source cache. <c>small</c> loads a script of about
/// 5 KB and ignores the size argument. <c>typing</c> runs <see cref="TypingBench"/>,
/// <c>interaction</c> runs <see cref="InteractionFrameBench"/>, <c>firstpaint</c> runs
/// <see cref="FirstPaintBench"/>, <c>relayout</c> runs
/// <see cref="RelayoutBench"/> and <c>pageopen</c> runs <see cref="PageOpenBench"/> instead.
/// </summary>
internal static class Program
{
    private static readonly string[] Pages = ["plain", "blocking", "defer", "module", "three", "fresh", "small"];

    private const int SmallCharacters = 5 * 1024;

    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "pageopen")
        {
            var openDir = Directory.CreateTempSubdirectory("starling-pageopen-");
            try
            {
                var opens = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 50;
                await PageOpenBench.RunAsync(openDir.FullName, opens, args.Length > 2 ? args[2] : null).ConfigureAwait(false);
            }
            finally
            {
                openDir.Delete(recursive: true);
            }

            return 0;
        }

        if (args.Length > 0 && args[0] == "firstpaint")
        {
            await FirstPaintBench.RunAsync(args.Length > 1 && args[1] != "all" ? args[1] : null,
                args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 11).ConfigureAwait(false);
            return 0;
        }

        if (args.Length > 0 && args[0] == "relayout")
        {
            var relayoutDir = Directory.CreateTempSubdirectory("starling-relayout-");
            try
            {
                await RelayoutBench.RunAsync(relayoutDir.FullName).ConfigureAwait(false);
            }
            finally
            {
                relayoutDir.Delete(recursive: true);
            }

            return 0;
        }

        if (args.Length > 0 && args[0] is "typing" or "interaction")
        {
            var inputDir = Directory.CreateTempSubdirectory("starling-input-");
            try
            {
                await (args[0] == "typing" ? TypingBench.RunAsync(inputDir.FullName) : InteractionFrameBench.RunAsync(inputDir.FullName,
                    args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : null, args.Length > 2 ? args[2] : null,
                    args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 40))
                    .ConfigureAwait(false);
            }
            finally
            {
                inputDir.Delete(recursive: true);
            }

            return 0;
        }

        var page = args.Length > 0 ? args[0] : "all";
        var characters = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 2 * 1024 * 1024;
        var passes = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 4;
        using var peak = new PeakMemory();
        var dir = Directory.CreateTempSubdirectory("starling-pageload-");
        try
        {
            WriteSite(dir.FullName, characters, passes);
            foreach (var name in page == "all" ? Pages : [page])
            {
                await MeasureAsync(dir.FullName, name, passes).ConfigureAwait(false);
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"peak working set {peak.Peak / (1024.0 * 1024):F0} MiB"));
        return 0;
    }

    private static void WriteSite(string dir, int characters, int passes)
    {
        var bundle = SyntheticBundle.Build(characters);
        for (var i = 0; i < 3; i++)
        {
            // A distinct first line gives each bundle its own source text.
            File.WriteAllText(Path.Combine(dir, $"bundle{i}.js"), $"/* bundle {i} */\n" + bundle);
        }

        File.WriteAllText(Path.Combine(dir, "style.css"), "body { font: 16px sans-serif; } p { margin: 1em; }\n");
        File.WriteAllText(Path.Combine(dir, "plain.html"), Head + Body);
        File.WriteAllText(Path.Combine(dir, "blocking.html"), Head + "<script src=bundle0.js></script>" + Body);
        File.WriteAllText(Path.Combine(dir, "defer.html"), Head + "<script defer src=bundle0.js></script>" + Body);
        File.WriteAllText(Path.Combine(dir, "module.html"), Head + "<script type=module src=bundle0.js></script>" + Body);
        File.WriteAllText(Path.Combine(dir, "three.html"),
            Head + "<script src=bundle0.js></script><script src=bundle1.js></script><script src=bundle2.js></script>" + Body);

        var small = SyntheticBundle.Build(SmallCharacters);
        for (var pass = 0; pass < passes; pass++)
        {
            File.WriteAllText(Path.Combine(dir, $"fresh{pass}.js"), $"/* fresh {pass} */\n" + bundle);
            File.WriteAllText(Path.Combine(dir, $"fresh-{pass}.html"), Head + $"<script src=fresh{pass}.js></script>" + Body);
            File.WriteAllText(Path.Combine(dir, $"small{pass}.js"), $"/* small {pass} */\n" + small);
            File.WriteAllText(Path.Combine(dir, $"small-{pass}.html"), Head + $"<script src=small{pass}.js></script>" + Body);
        }
    }

    private const string Head = "<!doctype html><html><head><link rel=stylesheet href=style.css>";
    private const string Body = "</head><body><h1>Title</h1><p>Content after the scripts.</p></body></html>";

    // Pass 0 is the first load in a fresh engine. The later passes load the
    // page again in the same engine.
    private static async Task MeasureAsync(string dir, string page, int passes)
    {
        var options = new RenderOptions(new ViewportSize(1024, 768)) { LocalFiles = LocalFileAccess.PageDirectory };
        var engine = new StarlingEngine();
        for (var pass = 0; pass < passes; pass++)
        {
            var file = page is "fresh" or "small" ? $"{page}-{pass}.html" : page + ".html";
            var url = new Uri(Path.Combine(dir, file)).AbsoluteUri;
            var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            var pauseBefore = GC.GetTotalPauseDuration();
            var sw = Stopwatch.StartNew();
            double? firstPaint = null;
            var result = await engine.LayoutPageAsync(url, options, onFirstPaint: _ => firstPaint = sw.Elapsed.TotalMilliseconds).ConfigureAwait(false);
            var total = sw.Elapsed.TotalMilliseconds;
            var allocated = (GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore) / (1024.0 * 1024);
            var pause = (GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds;

            // A page without script paints once, at the end of its load.
            firstPaint ??= total;
            if (!result.IsOk)
            {
                Console.WriteLine($"{page}: {result.Error.Message}");
                return;
            }

            result.Value.Dispose();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{page,-8} pass {pass}: first paint {firstPaint,6:F0} ms, load {total,6:F0} ms, allocated {allocated,5:F0} MiB, GC pause {pause,4:F0} ms"));
        }
    }
}
