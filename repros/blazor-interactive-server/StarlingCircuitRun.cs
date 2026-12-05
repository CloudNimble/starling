using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Starling.Engine;

namespace CircuitPrototype;

internal static class StarlingCircuitRun
{

    public static async Task<int> ExecuteAsync(string url, CircuitProbe probe, string artifacts, CancellationToken cancellationToken = default)
    {
        var log = new StringBuilder();
        void Line(string message)
        {
            Console.WriteLine(message);
            log.AppendLine(message);
        }

        Line($"SSR GET {url}");
        using var http = new HttpClient { BaseAddress = new Uri(url.TrimEnd('/') + "/") };
        var ssr = await http.GetStringAsync("", cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(artifacts, "ssr.html"), ssr, cancellationToken).ConfigureAwait(false);
        var script = await http.GetAsync("_framework/blazor.web.js", cancellationToken).ConfigureAwait(false);
        var scriptBytes = await script.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        Line($"SSR length={ssr.Length} has-typeahead={ssr.Contains("typeahead", StringComparison.OrdinalIgnoreCase)} has-blazor-script={ssr.Contains("blazor.web.js", StringComparison.OrdinalIgnoreCase)}");
        Line($"GET _framework/blazor.web.js status={(int)script.StatusCode} bytes={scriptBytes.Length}");
        if (scriptBytes.Length == 0)
        {
            Line("blazor.web.js is empty. Static web assets are not being served; a circuit cannot start.");
        }

        var before = probe.Snapshot();
        Line($"CIRCUITS before Starling opened={before.Opened.Length} inbound={before.Inbound}");

        await using var page = new PageSession(new RenderOptions(new ViewportSize(1024, 768), 16));
        Line("STARLING NavigateAsync");
        var load = await page.NavigateAsync(url, cancellationToken).ConfigureAwait(false);
        if (load.IsErr)
        {
            Line($"NAVIGATE FAILED: {load.Error.Message}");
            await WriteReportAsync(artifacts, log, probe, page, success: false, cancellationToken).ConfigureAwait(false);
            return 1;
        }

        Line($"NAVIGATED url={load.Value.Url} title={load.Value.Title}");
        await page.WaitForResourceFetchesAsync(cancellationToken).ConfigureAwait(false);

        // SignalR frames arrive on real I/O. AdvanceAsync only pumps Starling's event loop;
        // yield wall-clock time so the WebSocket can actually read/write.
        for (var i = 0; i < 80; i++)
        {
            await page.AdvanceAsync(elapsedMs: (i + 1) * 50, cancellationToken).ConfigureAwait(false);
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            var snap = probe.Snapshot();
            if (i is 0 or 9 or 19 or 39 or 79)
            {
                var cons = await page.GetConsoleAsync(cancellationToken).ConfigureAwait(false);
                Line($"pump {i + 1} circuits={snap.Opened.Length} inbound={snap.Inbound} console={cons.Count}");
                foreach (var entry in cons.Skip(Math.Max(0, cons.Count - 5)))
                {
                    Line($"  CONSOLE {entry}");
                }
            }

            if (snap.Opened.Length > 0)
            {
                Line($"CIRCUIT after {i + 1} pumps opened={snap.Opened.Length} inbound={snap.Inbound}");
                break;
            }
        }

        await DumpPageAsync(page, artifacts, "after-load", log, cancellationToken).ConfigureAwait(false);

        var inputs = await page.QueryAsync("input", cancellationToken).ConfigureAwait(false);
        Line($"INPUTS {inputs.Count}");
        foreach (var input in inputs)
        {
            Line($"  <{input.TagName} id={input.Id}> value={input.Value} text={Trim(input.Text)}");
        }

        var afterLoad = probe.Snapshot();
        if (afterLoad.Opened.Length == 0)
        {
            Line("NO CIRCUIT after load+pump. Typeahead interactivity cannot run.");
            await WriteReportAsync(artifacts, log, probe, page, success: false, cancellationToken).ConfigureAwait(false);
            return 1;
        }

        Line("CLICK input then FOCUS then TYPE ap");
        var inboundBeforeType = probe.Snapshot().Inbound;
        try
        {
            await page.ClickAsync("input", cancellationToken).ConfigureAwait(false);
            await page.FocusAsync("input", cancellationToken).ConfigureAwait(false);
            await page.TypeTextAsync("ap", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Line($"TYPE FAILED: {ex.GetType().Name}: {ex.Message}");
        }
        for (var i = 0; i < 20; i++)
        {
            await page.AdvanceAsync(elapsedMs: 4100 + (i * 50), cancellationToken).ConfigureAwait(false);
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }

        var typed = await page.QueryAsync("input", cancellationToken).ConfigureAwait(false);
        Line($"INPUT after type value={typed.FirstOrDefault()?.Value} inbound {inboundBeforeType}->{probe.Snapshot().Inbound}");

        var options = await page.QueryAsync("[data-option]", cancellationToken).ConfigureAwait(false);
        Line($"OPTIONS after type {options.Count}");
        foreach (var option in options)
        {
            Line($"  option html={Trim(option.Html)} text={Trim(option.Text)}");
        }

        await DumpPageAsync(page, artifacts, "after-type", log, cancellationToken).ConfigureAwait(false);

        if (options.Count == 0)
        {
            Line("NO OPTIONS after typing. Circuit may be open but input did not reach the component.");
            await WriteReportAsync(artifacts, log, probe, page, success: false, cancellationToken).ConfigureAwait(false);
            return 1;
        }

        Line("CLICK [data-option='Apple']");
        await page.ClickAsync("[data-option='Apple']", cancellationToken).ConfigureAwait(false);
        await page.AdvanceAsync(elapsedMs: 4500, cancellationToken).ConfigureAwait(false);

        var selected = await page.QueryAsync("[data-selected]", cancellationToken).ConfigureAwait(false);
        Line($"SELECTED nodes={selected.Count} text={string.Join("|", selected.Select(s => Trim(s.Text)))}");
        await DumpPageAsync(page, artifacts, "after-click", log, cancellationToken).ConfigureAwait(false);

        var afterClick = probe.Snapshot();
        Line($"CIRCUITS after click opened={afterClick.Opened.Length} inbound={afterClick.Inbound}");

        var ok = selected.Any(s => s.Text.Contains("Apple", StringComparison.OrdinalIgnoreCase))
            && afterClick.Opened.Length > 0
            && afterClick.Inbound > 0;
        await WriteReportAsync(artifacts, log, probe, page, ok, cancellationToken).ConfigureAwait(false);
        Line(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }

    private static async Task DumpPageAsync(PageSession page, string artifacts, string name, StringBuilder log, CancellationToken cancellationToken)
    {
        var console = await page.GetConsoleAsync(cancellationToken).ConfigureAwait(false);
        var network = await page.GetNetworkAsync(cancellationToken).ConfigureAwait(false);
        var body = await page.QueryAsync("body", cancellationToken).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(new
        {
            console = console.Select(e => e.ToString()).ToArray(),
            network = network.Select(e => e.ToString()).ToArray(),
            body = body.Select(e => e.Html).ToArray()
        }, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(Path.Combine(artifacts, name + ".json"), json, cancellationToken).ConfigureAwait(false);
        log.AppendLine($"DUMP {name} console={console.Count} network={network.Count}");
        foreach (var entry in console.Take(40))
        {
            log.AppendLine($"  CONSOLE {entry}");
        }

        foreach (var entry in network.Take(40))
        {
            log.AppendLine($"  NET {entry}");
        }

        try
        {
            using var frame = await page.RenderAsync(cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(Path.Combine(artifacts, name + ".rgba"), frame.Rgba.ToArray(), cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(artifacts, name + ".rgba.txt"), $"{frame.Width}x{frame.Height}", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.AppendLine($"  RENDER FAILED {ex.Message}");
        }
    }

    private static string Trim(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        var flat = value.Replace('\n', ' ').Replace('\r', ' ');
        return flat.Length <= 180 ? flat : flat[..180] + "…";
    }

    private static async Task WriteReportAsync(string artifacts, StringBuilder log, CircuitProbe probe, PageSession page, bool success, CancellationToken cancellationToken)
    {
        var snapshot = probe.Snapshot();
        var gaps = new StringBuilder();
        gaps.AppendLine("# Starling × Blazor Interactive Server — prototype report");
        gaps.AppendLine();
        gaps.AppendLine($"Result: {(success ? "PASS" : "FAIL")}");
        gaps.AppendLine();
        gaps.AppendLine("## Circuit probe (server)");
        gaps.AppendLine();
        gaps.AppendLine($"- Opened: {snapshot.Opened.Length} ({string.Join(", ", snapshot.Opened)})");
        gaps.AppendLine($"- Closed: {snapshot.Closed.Length}");
        gaps.AppendLine($"- Inbound activities: {snapshot.Inbound}");
        gaps.AppendLine();
        gaps.AppendLine("## Driver log");
        gaps.AppendLine();
        gaps.AppendLine("```");
        gaps.Append(log);
        gaps.AppendLine("```");
        gaps.AppendLine();
        gaps.AppendLine("## What this means for a Starling PR");
        gaps.AppendLine();
        if (success)
        {
            gaps.AppendLine("Starling loaded `blazor.web.js`, opened a SignalR circuit, delivered input, and the typeahead selected Apple.");
            gaps.AppendLine("Breakdance can host Kestrel + Interactive Server and drive it with `PageSession`.");
        }
        else if (snapshot.Opened.Length == 0)
        {
            gaps.AppendLine("No circuit opened. `blazor.web.js` did not complete `Blazor.start()` / SignalR handshake against this host.");
            gaps.AppendLine("Inspect `after-load.json` console and network dumps.");
            gaps.AppendLine();
            gaps.AppendLine("Likely Starling gaps to PR:");
            gaps.AppendLine("- WebSocket (or long-poll) client used by `blazor.web.js` / SignalR");
            gaps.AppendLine("- Missing browser APIs `blazor.web.js` calls (EventSource, fetch streams, history, MutationObserver, etc.)");
            gaps.AppendLine("- Script module / `_framework/blazor.web.js` execution");
            gaps.AppendLine("- Keep pumping `AdvanceAsync` while the WebSocket stays open (circuit is not a one-shot load)");
        }
        else
        {
            gaps.AppendLine("A circuit opened, but typing/clicking did not update the typeahead DOM.");
            gaps.AppendLine("Likely Starling gaps to PR:");
            gaps.AppendLine("- `input` / `beforeinput` events vs Blazor `@oninput`");
            gaps.AppendLine("- Click targeting (`ClickAsync` sends events at 0,0 of the first match)");
            gaps.AppendLine("- DOM patches from Blazor's render batch not applied");
        }

        await File.WriteAllTextAsync(Path.Combine(artifacts, "REPORT.md"), gaps.ToString(), cancellationToken).ConfigureAwait(false);
        var projectRoot = Path.GetFullPath(Path.Combine(artifacts, ".."));
        await File.WriteAllTextAsync(Path.Combine(projectRoot, "GAPS.md"), gaps.ToString(), cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(projectRoot, "STARLING-PR.md"), gaps.ToString(), cancellationToken).ConfigureAwait(false);
    }

}
