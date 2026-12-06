// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Text;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.PropertiesValues;
using Starling.Dom;
using Starling.Html;

namespace Starling.Bench;

/// <summary>
/// Styles a page from an empty cascade cache again and again and prints the
/// median time and the allocation per cascade. Pages: the generated list of
/// <see cref="InteractionRestyleBench"/> at 1,000 and 10,000 items, and the
/// github, xcom-nasa and nginx.org snapshots with their local stylesheets.
/// <c>--types</c> also prints the types that the cascades allocate most, from
/// the runtime's allocation samples.
/// </summary>
internal static class FirstCascadeProgram
{
    private const int Warmup = 5;
    private const int Runs = 15;

    public static int Run(string[] args)
    {
        var types = args.Contains("--types");
        var filter = args.FirstOrDefault(arg => !arg.StartsWith("--", StringComparison.Ordinal));
        foreach (var (name, build) in Pages())
        {
            if (filter is not null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var (doc, engine) = build();
            Measure(name, doc, engine, types);
        }

        return 0;
    }

    private static IEnumerable<(string Name, Func<(Document, StyleEngine)> Build)> Pages()
    {
        yield return ("list-1000", () => ListPage(1_000));
        yield return ("list-10000", () => ListPage(10_000));
        yield return ("github", () => Snapshot(Path.Combine(Fixtures.RepoRoot, "testdata", "sites", "github", "index.html")));
        yield return ("xcom-nasa", () => Snapshot(Path.Combine(Fixtures.RepoRoot, "testdata", "sites", "xcom-nasa", "index.html")));
        yield return ("nginx", () => Snapshot(Fixtures.NginxHtmlPath));
    }

    private static (Document, StyleEngine) ListPage(int items)
    {
        var html = new StringBuilder("<body><ul>");
        for (var i = 0; i < items; i++)
        {
            html.Append("<li data-n=\"").Append(i).Append("\"><span>item</span></li>");
        }

        var doc = HtmlParser.Parse(html.Append("</ul></body>").ToString());
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.AddStyleSheet(CssParser.ParseStyleSheet(InteractionRestyleBench.Css));
        return (doc, engine);
    }

    private static (Document, StyleEngine) Snapshot(string path)
    {
        var dir = Path.GetDirectoryName(path)!;
        var doc = HtmlParser.Parse(File.ReadAllText(path));
        var engine = new StyleEngine(new CustomPropertyRegistry());
        engine.MediaContext = engine.MediaContext with { ViewportWidthPx = 1280, ViewportHeightPx = 720 };
        foreach (var element in doc.Descendants().OfType<Element>())
        {
            if (element.LocalName == "style")
            {
                engine.AddStyleSheet(CssParser.ParseStyleSheet(element.TextContent));
            }
            else if (element.LocalName == "link"
                && element.GetAttribute("rel")?.Contains("stylesheet", StringComparison.OrdinalIgnoreCase) == true
                && element.GetAttribute("href") is { } href
                && !href.Contains("//", StringComparison.Ordinal))
            {
                var file = Path.Combine(dir, href.Split('?', '#')[0].TrimStart('/'));
                if (File.Exists(file))
                {
                    engine.AddStyleSheet(CssParser.ParseStyleSheet(File.ReadAllText(file)));
                }
            }
        }

        return (doc, engine);
    }

    private static void Measure(string name, Document doc, StyleEngine engine, bool types)
    {
        var root = doc.DocumentElement!;
        var elements = doc.Descendants().OfType<Element>().Count();
        for (var i = 0; i < Warmup; i++)
        {
            engine.PrecomputeTree(root, new CascadeCache());
        }

        var workBefore = engine.WorkCounts;
        using var sampler = types ? new AllocationSampler() : null;
        var times = new double[Runs];
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        for (var i = 0; i < Runs; i++)
        {
            var sw = Stopwatch.StartNew();
            engine.PrecomputeTree(root, new CascadeCache());
            times[i] = sw.Elapsed.TotalMilliseconds;
        }

        var bytes = (GC.GetTotalAllocatedBytes(precise: true) - before) / (double)Runs;
        Array.Sort(times);
        var work = engine.WorkCounts;
        Console.WriteLine(
            $"{name}: {elements} elements, median {times[Runs / 2]:F2} ms, {bytes / 1024 / 1024:F2} MB per cascade "
            + $"({bytes / elements / 1024:F2} KB per element), {(work.Cascaded - workBefore.Cascaded) / Runs} cascaded "
            + $"and {(work.Shared - workBefore.Shared) / Runs} shared per cascade");
        if (sampler is not null)
        {
            foreach (var (type, sampled) in sampler.Top(25))
            {
                Console.WriteLine($"  {sampled / (double)Runs / 1024 / 1024,8:F2} MB  {type}");
            }
        }
    }

    // The runtime reports a sample about every 100 KB allocated, with the
    // type of the object that crossed the line and the bytes since the last.
    private sealed class AllocationSampler : EventListener
    {
        private readonly Dictionary<string, long> _bytes = new(StringComparer.Ordinal);

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
            {
                EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            if (data.EventName != "GCAllocationTick_V4" || data.Payload is null)
            {
                return;
            }

            var type = data.Payload[data.PayloadNames!.IndexOf("TypeName")] as string ?? "?";
            var amount = Convert.ToInt64(data.Payload[data.PayloadNames!.IndexOf("AllocationAmount64")]);
            lock (_bytes)
            {
                _bytes[type] = _bytes.GetValueOrDefault(type) + amount;
            }
        }

        public List<(string Type, long Bytes)> Top(int count)
        {
            lock (_bytes)
            {
                return [.. _bytes.OrderByDescending(pair => pair.Value).Take(count).Select(pair => (pair.Key, pair.Value))];
            }
        }
    }
}
