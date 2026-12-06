using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Starling.Common.Diagnostics;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Js.Bytecode;
using Starling.Js.Hosting;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Url;
using StarlingUrl = global::Starling.Url.Url;
using Starling.Net.Fetch;

namespace Starling.Bindings.Backend;

/// <summary>
/// Starling-backend half of HTML §4.12.1 "prepare a script" for the dynamic
/// (<c>src</c>-set-from-JS / runtime-injected) path. Moved here from
/// <c>Starling.Engine.DynamicScriptRunner</c> so the engine no longer touches
/// the JS realm — the dynamic-script + <see cref="ScriptSrcHook"/> coupling now
/// lives entirely inside the backend, as the seam contract requires.
/// </summary>
/// <remarks>
/// Behavior is unchanged from the engine's previous implementation: when JS
/// sets <c>src</c> on a not-yet-started <c>&lt;script&gt;</c>, queue it; the
/// session's pump fetches it, executes it on the shared realm, and fires
/// <c>load</c>/<c>error</c>. The "already started" flag is tracked per element
/// so the parser-batch and any dynamically-run script never run twice.
/// </remarks>
internal sealed class StarlingDynamicScriptRunner
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _log;
    private readonly ILogger _jsConsoleLog;
    private readonly JsRuntime _runtime;
    private readonly StarlingUrl _baseUrl;
    private readonly ScriptFetcherDelegate _fetch;
    private readonly Func<Net.Csp.CspList> _documentCsp;
    private readonly Func<Net.LocalFileGuard> _localFiles;
    private readonly Func<StarlingUrl, string, Element, CancellationToken, Task> _runModule;

    private readonly Queue<Element> _pending = new();

    public StarlingDynamicScriptRunner(
        ILoggerFactory loggerFactory, JsRuntime runtime, StarlingUrl baseUrl,
        ScriptFetcherDelegate fetch,
        Func<Net.Csp.CspList> documentCsp,
        Func<Net.LocalFileGuard> localFiles,
        Func<StarlingUrl, string, Element, CancellationToken, Task> runModule)
    {
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _log = _loggerFactory.CreateLogger<StarlingDynamicScriptRunner>();
        _jsConsoleLog = _loggerFactory.CreateLogger("Starling.engine.js");
        _runtime = runtime;
        _baseUrl = baseUrl;
        _fetch = fetch;
        _documentCsp = documentCsp;
        _localFiles = localFiles;
        _runModule = runModule;
    }

    /// <summary>True when at least one src-triggered script is waiting to be
    /// fetched+executed.</summary>
    public bool HasPending => _pending.Count > 0;

    /// <summary>Hook target wired into <see cref="ScriptSrcHook"/>: queue a
    /// script whose <c>src</c> was just set, unless it already started. Runs
    /// synchronously on the JS thread, so it only enqueues.</summary>
    public void OnSrcSet(Element script)
    {
        if (script.ScriptAlreadyStarted)
        {
            return;
        }

        script.ScriptAlreadyStarted = true;
        _pending.Enqueue(script);
    }

    /// <summary>Queue a script-inserted external <c>&lt;script&gt;</c> for the
    /// deferred phase. Idempotent.</summary>
    public void EnqueueInjectedExternal(Element script) => OnSrcSet(script);

    /// <summary>Queue a script-inserted module script. Idempotent.</summary>
    public void EnqueueInjectedModule(Element script) => OnSrcSet(script);

    /// <summary>Queue a parser-inserted <c>async</c> or <c>defer</c> script
    /// that the parser has already marked started.</summary>
    public void EnqueueParserInserted(Element script) => _pending.Enqueue(script);

    /// <summary>Fetch and run a parser-blocking script before returning, then
    /// fire load or error at it (HTML §13.2.6.4.8).</summary>
    public void RunBlocking(Element script, CancellationToken ct) => RunOneAsync(script, ct).GetAwaiter().GetResult();

    /// <summary>Drain every queued script: fetch, execute on the realm, then
    /// fire load/error. Each execution can enqueue the next script, so we loop
    /// until the queue empties. Returns the count processed.</summary>
    public async Task<int> DrainAsync(CancellationToken ct)
    {
        var processed = 0;
        while (_pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var script = _pending.Dequeue();
            await RunOneAsync(script, ct).ConfigureAwait(false);
            processed++;
        }
        return processed;
    }

    private async Task RunOneAsync(Element script, CancellationToken ct)
    {
        if (StarlingScriptSession.IsModuleType(script))
        {
            await RunModuleAsync(script, ct).ConfigureAwait(false);
            return;
        }

        if (!StarlingScriptSession.IsClassicJavascriptType(script))
        {
            return;
        }

        var src = script.GetAttribute("src");
        if (string.IsNullOrWhiteSpace(src))
        {
            FireEvent(script, "error");
            return;
        }

        var absolute = ResolveAbsolute(src, _baseUrl);
        if (absolute is null)
        {
            StarlingDynamicScriptRunnerLog.UnresolvableSrc(_log, src);
            FireEvent(script, "error");
            return;
        }

        ScriptSource? source;
        try
        {
            source = await _fetch(absolute, CorsSettingsAttribute.Parse(script.GetAttribute("crossorigin")), Metadata(script), CspFor(script), _localFiles(), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StarlingDynamicScriptRunnerLog.DynamicScriptFetchFailed(_log, ex, absolute);
            source = null;
        }

        if (source is null)
        {
            FireEvent(script, "error");
            return;
        }

        var label = absolute.ToString();
        var document = script.OwnerDocument;
        _runtime.WithActiveVm(() =>
        {
            var previousScript = document?.CurrentScript;
            try
            {
                if (document is not null)
                {
                    document.CurrentScript = script;
                }

                var program = ParsedSourceCache.Shared.ParseScript(source.Text);
                var chunk = JsCompiler.Compile(program);
                if (document is null)
                {
                    new JsVm(_runtime).Run(chunk);
                }
                else
                {
                    using var external = Html.DynamicMarkupInsertion.For(document).EnterExternalScript();
                    new JsVm(_runtime).Run(chunk);
                }
                StarlingTelemetry.Counter("engine.script.dynamic.ok", 1);
            }
            catch (JsThrow ex)
            {
                StarlingTelemetry.Counter("engine.script.dynamic.failed", 1);
                var canceled = source.MutedErrors ? ErrorReporting.FireMutedError(_runtime.Realm) : ErrorReporting.FireError(_runtime.Realm, ex.Value, ex);
                if (!canceled)
                {
                    StarlingDynamicScriptRunnerLog.UncaughtDynamicScriptError(
                        _jsConsoleLog, label, StarlingScriptSession.DescribeThrow(ex.Value));
                }
            }
            catch (Exception ex)
            {
                StarlingTelemetry.Counter("engine.script.dynamic.failed", 1);
                StarlingDynamicScriptRunnerLog.DynamicScriptRunFailed(_jsConsoleLog, ex, label);
            }
            finally
            {
                if (document is not null)
                {
                    document.CurrentScript = previousScript;
                }
            }
        });

        // HTML §4.12.1.1: load follows the run even when the script threw.
        FireEvent(script, "load");
    }

    /// <summary>HTML §4.12.1.1 for a script-inserted module script, which
    /// runs as soon as its graph is ready. The session fires error when the
    /// graph cannot be fetched and load after an external module runs.</summary>
    private async Task RunModuleAsync(Element script, CancellationToken ct)
    {
        var src = script.GetAttribute("src");
        if (src is null)
        {
            var inline = script.TextContent;
            if (!string.IsNullOrWhiteSpace(inline))
            {
                await RunModuleEntryAsync(_baseUrl, inline, script, "<inserted inline module>", ct).ConfigureAwait(false);
            }

            return;
        }

        var absolute = string.IsNullOrEmpty(src) ? null : ResolveAbsolute(src, _baseUrl);
        if (absolute is null)
        {
            StarlingDynamicScriptRunnerLog.UnresolvableSrc(_log, src);
            FireEvent(script, "error");
            return;
        }

        // HTML §4.12.1: a module script is fetched in cors mode even without crossorigin.
        var cors = CorsSettingsAttribute.Parse(script.GetAttribute("crossorigin")) is CorsSettings.UseCredentials
            ? CorsSettings.UseCredentials
            : CorsSettings.Anonymous;
        ScriptSource? source;
        try
        {
            source = await _fetch(absolute, cors, Metadata(script), CspFor(script), _localFiles(), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StarlingDynamicScriptRunnerLog.DynamicScriptFetchFailed(_log, ex, absolute);
            source = null;
        }

        if (source is null)
        {
            FireEvent(script, "error");
            return;
        }

        await RunModuleEntryAsync(absolute, source.Text, script, absolute.ToString(), ct).ConfigureAwait(false);
    }

    private async Task RunModuleEntryAsync(StarlingUrl url, string source, Element script, string label, CancellationToken ct)
    {
        try
        {
            await _runModule(url, source, script, ct).ConfigureAwait(false);
        }
        catch (ScriptThrow ex)
        {
            StarlingTelemetry.Counter("engine.script.dynamic.failed", 1);
            StarlingDynamicScriptRunnerLog.UncaughtDynamicScriptError(_jsConsoleLog, label, ex.Message);
        }
    }

    private void FireEvent(Element script, string type)
    {
        _runtime.WithActiveVm(() =>
        {
            try
            {
                script.DispatchEvent(new Event(type));
            }
            catch (Exception ex)
            {
                StarlingDynamicScriptRunnerLog.DynamicScriptEventHandlerThrew(_jsConsoleLog, ex, type);
            }
        });
    }

    // HTML "prepare the script element": a script-inserted element's request carries its nonce.
    private static Net.Csp.RequestMetadata Metadata(Element script) =>
        new(Net.Csp.RequestDestination.Script, ReflectedAttributes.GetNonce(script), Net.Csp.ParserMetadata.NotParserInserted);

    private Net.Csp.CspList CspFor(Element script) => DocumentCsp.ForElement(script) ?? _documentCsp();

    private static StarlingUrl? ResolveAbsolute(string href, StarlingUrl? baseUrl)
    {
        var parsed = baseUrl is null
            ? UrlParser.Parse(href)
            : UrlParser.Parse(href, baseUrl);
        return parsed.IsOk ? parsed.Value : null;
    }
}

internal static partial class StarlingDynamicScriptRunnerLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "could not resolve dynamic <script src='{Src}'>")]
    public static partial void UnresolvableSrc(ILogger logger, string src);

    [LoggerMessage(Level = LogLevel.Warning, Message = "dynamic script fetch failed: {Absolute}")]
    public static partial void DynamicScriptFetchFailed(ILogger logger, Exception ex, object absolute);

    [LoggerMessage(Level = LogLevel.Warning, Message = "uncaught dynamic script error ({Label}): {JsMessage}")]
    public static partial void UncaughtDynamicScriptError(ILogger logger, string label, string jsMessage);

    [LoggerMessage(Level = LogLevel.Warning, Message = "dynamic script compile/run failure ({Label})")]
    public static partial void DynamicScriptRunFailed(ILogger logger, Exception ex, string label);

    [LoggerMessage(Level = LogLevel.Warning, Message = "dynamic script '{EventType}' handler threw")]
    public static partial void DynamicScriptEventHandlerThrew(ILogger logger, Exception ex, string eventType);
}
