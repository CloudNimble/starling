// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Starling.Common.Diagnostics;
using Starling.Dom;

namespace Starling.Engine;

/// <summary>
/// Budgets for one <see cref="StarlingEngine.RenderAsync"/> call. Each measures only that render, so other pages
/// in the process and earlier renders never count against it. Null means no limit for that dimension.
/// </summary>
public sealed record RenderRozOptions
{
    public static RenderRozOptions Default { get; } = new();

    /// <summary>Milliseconds since the render started.</summary>
    public int? MaxRenderWallTimeMs { get; init; } = 30_000;

    /// <summary>
    /// Managed bytes that the render's own work allocated since it started, garbage included. Work that runs in
    /// the render's execution context counts, whichever thread runs it.
    /// </summary>
    public long? MaxAllocatedBytes { get; init; } = 8L * 1024 * 1024 * 1024;

    public int? MaxDomDepth { get; init; } = 4096;

    public int? MaxDomNodes { get; init; } = 2_000_000;
}

/// <summary>A budget in <see cref="RenderRozOptions"/>.</summary>
public enum RenderLimit
{
    Unknown = 0,

    /// <summary><see cref="RenderRozOptions.MaxRenderWallTimeMs"/>, in milliseconds.</summary>
    WallTime,

    /// <summary><see cref="RenderRozOptions.MaxAllocatedBytes"/>, in bytes.</summary>
    AllocatedBytes,

    /// <summary><see cref="RenderRozOptions.MaxDomDepth"/>, in ancestors.</summary>
    DomDepth,

    /// <summary><see cref="RenderRozOptions.MaxDomNodes"/>, in nodes.</summary>
    DomNodes,
}

/// <summary>Where in <see cref="StarlingEngine.RenderAsync"/> a budget was checked.</summary>
public enum RenderStage
{
    Unknown = 0,
    ParsedHtml,
    FetchedResources,
    RanScripts,
    FetchedBackgrounds,
    RenderedDocument,
    SavedPng,
}

/// <summary>A render that went over <paramref name="Limit"/>: <paramref name="Measured"/> exceeds
/// <paramref name="Allowed"/>, both in the limit's unit.</summary>
public sealed record RenderLimitExceeded(RenderLimit Limit, RenderStage Stage, long Measured, long Allowed)
{
    public string Message => $"Roz limit exceeded ({StageName}): {Description}.";

    private string StageName => Stage switch
    {
        RenderStage.ParsedHtml => "post_parse_html",
        RenderStage.FetchedResources => "post_fetch_resources",
        RenderStage.RanScripts => "post_scripts",
        RenderStage.FetchedBackgrounds => "post_fetch_backgrounds",
        RenderStage.RenderedDocument => "post_render_document",
        RenderStage.SavedPng => "post_save_png",
        _ => "unknown",
    };

    private string Description => Limit switch
    {
        RenderLimit.WallTime => $"render time {Measured}ms > {Allowed}ms",
        RenderLimit.AllocatedBytes => $"allocated {Measured} bytes > {Allowed} bytes",
        RenderLimit.DomDepth => $"DOM depth {Measured} > {Allowed}",
        RenderLimit.DomNodes => $"DOM nodes {Measured} > {Allowed}",
        _ => $"{Measured} > {Allowed}",
    };
}

/// <summary>Checks one render against its <see cref="RenderRozOptions"/>. Create it inside the render's async
/// method, so the allocation meter it starts belongs to that render's execution context.</summary>
internal sealed class RozRuntime(RenderRozOptions options, ILoggerFactory loggerFactory)
{
    private readonly ILogger _log = loggerFactory.CreateLogger("Starling.engine.roz");
    private readonly long _started = Stopwatch.GetTimestamp();
    private readonly RenderAllocationMeter _allocations = RenderAllocationMeter.Start();

    public RenderLimitExceeded? Checkpoint(RenderStage stage)
    {
        var elapsedMs = (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        if (options.MaxRenderWallTimeMs is int maxWallMs && maxWallMs > 0 && elapsedMs > maxWallMs)
        {
            return Exceeded(new RenderLimitExceeded(RenderLimit.WallTime, stage, elapsedMs, maxWallMs), "engine.roz.time_limit");
        }

        var allocated = _allocations.AllocatedBytes;
        Activity.Current?.SetTag("roz.allocated_bytes", allocated);        if (options.MaxAllocatedBytes is long maxAllocated && maxAllocated > 0 && allocated > maxAllocated)
        {
            return Exceeded(new RenderLimitExceeded(RenderLimit.AllocatedBytes, stage, allocated, maxAllocated), "engine.roz.allocated_limit");
        }

        return null;
    }

    public RenderLimitExceeded? CheckDomBudget(Document document, RenderStage stage)
    {
        var maxDepth = options.MaxDomDepth;
        var maxNodes = options.MaxDomNodes;
        if ((maxDepth is null || maxDepth <= 0) && (maxNodes is null || maxNodes <= 0))
        {
            return null;
        }

        var visited = 0;
        var stack = new Stack<(Node Node, int Depth)>();
        stack.Push((document, 0));
        while (stack.Count > 0)
        {
            var (node, depth) = stack.Pop();
            visited++;
            if (maxDepth is int depthLimit && depthLimit > 0 && depth > depthLimit)
            {
                return Exceeded(new RenderLimitExceeded(RenderLimit.DomDepth, stage, depth, depthLimit), "engine.roz.dom_depth_limit");
            }

            if (maxNodes is int nodeLimit && nodeLimit > 0 && visited > nodeLimit)
            {
                return Exceeded(new RenderLimitExceeded(RenderLimit.DomNodes, stage, visited, nodeLimit), "engine.roz.dom_nodes_limit");
            }

            for (var child = node.LastChild; child is not null; child = child.PreviousSibling)
            {
                stack.Push((child, depth + 1));
            }
        }

        Activity.Current?.SetTag("roz.dom_nodes", visited);
        return null;
    }

    private RenderLimitExceeded Exceeded(RenderLimitExceeded exceeded, string counter)
    {
        StarlingTelemetry.Counter(counter, 1);
        RozRuntimeLog.LimitExceeded(_log, exceeded.Message);
        return exceeded;
    }
}

/// <summary>
/// The managed bytes one render allocated. The meter rides the render's execution context: each time a thread
/// enters or leaves that context, the thread's allocation counter is read, so awaits that resume on other threads,
/// parallel fetches and threads the render starts all count, and a concurrent render on the same threads does not.
/// Work queued without the context, such as runtime I/O callbacks, does not count. A parallel branch still running
/// on another thread counts once it leaves the context.
/// </summary>
internal sealed class RenderAllocationMeter
{
    private static readonly AsyncLocal<RenderAllocationMeter?> s_current = new(OnCurrentChanged);

    [ThreadStatic]
    private static long t_mark;

    private long _settled;

    private RenderAllocationMeter()
    {
    }

    public long AllocatedBytes
    {
        get
        {
            var settled = Interlocked.Read(ref _settled);
            return ReferenceEquals(s_current.Value, this) ? settled + GC.GetAllocatedBytesForCurrentThread() - t_mark : settled;
        }
    }

    /// <summary>A meter that counts from now in the caller's execution context. An async method that calls this
    /// keeps the meter to itself and what it starts, since the caller's context is restored when it returns.</summary>
    public static RenderAllocationMeter Start()
    {
        var meter = new RenderAllocationMeter();
        s_current.Value = meter;
        return meter;
    }

    private static void OnCurrentChanged(AsyncLocalValueChangedArgs<RenderAllocationMeter?> change)
    {
        var now = GC.GetAllocatedBytesForCurrentThread();
        if (change.PreviousValue is { } previous)
        {
            Interlocked.Add(ref previous._settled, now - t_mark);
        }

        if (change.CurrentValue is not null)
        {
            t_mark = now;
        }
    }
}
