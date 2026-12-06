// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Globalization;
using Starling.Engine;
using Starling.JsEngineBench;
using Starling.Net;

namespace Starling.PageLoadBench;

/// <summary>
/// Loads pages that carry generated bundles from <c>file:</c> URLs and prints
/// the time to first paint and to the end of the load, in milliseconds.
/// Usage: <c>[page] [characters] [passes]</c>. Page is <c>plain</c> (no script),
/// <c>blocking</c>, <c>defer</c>, <c>module</c>, <c>three</c> or <c>all</c>. <c>typing</c> runs <see cref="TypingBench"/> instead.
/// </summary>
internal static class Program
{
    private static readonly string[] Pages = ["plain", "blocking", "defer", "module", "three"];

    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "typing")
        {
            var typingDir = Directory.CreateTempSubdirectory("starling-typing-");
            try
            {
                await TypingBench.RunAsync(typingDir.FullName).ConfigureAwait(false);
            }
            finally
            {
                typingDir.Delete(recursive: true);
            }

            return 0;
        }

        var page = args.Length > 0 ? args[0] : "all";
        var characters = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 2 * 1024 * 1024;
        var passes = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 4;
        var dir = Directory.CreateTempSubdirectory("starling-pageload-");
        try
        {
            WriteSite(dir.FullName, characters);
            foreach (var name in page == "all" ? Pages : [page])
            {
                await MeasureAsync(dir.FullName, name, passes).ConfigureAwait(false);
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }

        return 0;
    }

    private static void WriteSite(string dir, int characters)
    {
        for (var i = 0; i < 3; i++)
        {
            // A distinct first line gives each bundle its own source text.
            File.WriteAllText(Path.Combine(dir, $"bundle{i}.js"), $"/* bundle {i} */\n" + SyntheticBundle.Build(characters));
        }

        File.WriteAllText(Path.Combine(dir, "style.css"), "body { font: 16px sans-serif; } p { margin: 1em; }\n");
        const string Head = "<!doctype html><html><head><link rel=stylesheet href=style.css>";
        const string Body = "</head><body><h1>Title</h1><p>Content after the scripts.</p></body></html>";
        File.WriteAllText(Path.Combine(dir, "plain.html"), Head + Body);
        File.WriteAllText(Path.Combine(dir, "blocking.html"), Head + "<script src=bundle0.js></script>" + Body);
        File.WriteAllText(Path.Combine(dir, "defer.html"), Head + "<script defer src=bundle0.js></script>" + Body);
        File.WriteAllText(Path.Combine(dir, "module.html"), Head + "<script type=module src=bundle0.js></script>" + Body);
        File.WriteAllText(Path.Combine(dir, "three.html"),
            Head + "<script src=bundle0.js></script><script src=bundle1.js></script><script src=bundle2.js></script>" + Body);
    }

    // Pass 0 is the first load in a fresh engine. The later passes reload the
    // page in the same engine.
    private static async Task MeasureAsync(string dir, string page, int passes)
    {
        var url = new Uri(Path.Combine(dir, page + ".html")).AbsoluteUri;
        var options = new RenderOptions(new ViewportSize(1024, 768)) { LocalFiles = LocalFileAccess.PageDirectory };
        var engine = new StarlingEngine();
        for (var pass = 0; pass < passes; pass++)
        {
            var sw = Stopwatch.StartNew();
            double? firstPaint = null;
            var result = await engine.LayoutPageAsync(url, options, onFirstPaint: _ => firstPaint = sw.Elapsed.TotalMilliseconds).ConfigureAwait(false);
            var total = sw.Elapsed.TotalMilliseconds;

            // A page without script paints once, at the end of its load.
            firstPaint ??= total;
            if (!result.IsOk)
            {
                Console.WriteLine($"{page}: {result.Error.Message}");
                return;
            }

            result.Value.Dispose();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{page,-8} pass {pass}: first paint {firstPaint,6:F0} ms, load {total,6:F0} ms"));
        }
    }
}
