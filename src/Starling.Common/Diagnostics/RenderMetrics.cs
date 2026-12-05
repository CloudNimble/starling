namespace Starling.Common.Diagnostics;

/// <summary>
/// Canonical names for the render/host telemetry the engine emits through
/// <see cref="StarlingTelemetry"/>. Producers and the telemetry daemon both
/// reference these constants so a metric name never drifts between the side
/// that records it and the side that queries/correlates it.
///
/// Convention: <see cref="StarlingTelemetry.Span"/> takes (area, operation) and the
/// resulting span name is <c>area.operation</c>; <see cref="StarlingTelemetry.Counter"/>
/// and <see cref="StarlingTelemetry.Gauge"/> take the full instrument name. The
/// constants below follow that split — area/op pairs for spans, full names for
/// counters and gauges.
/// </summary>
public static class RenderMetrics
{
    // ── Span areas (StarlingTelemetry.Span first argument) ─────────────────
    public const string GuiArea = "gui";
    public const string LayoutArea = "layout";
    public const string ShellArea = "shell";

    // ── Span operations (second argument) → span name "<area>.<operation>" ──
    /// <summary>gui.frame — host per-frame loop span; the root every paint phase nests under.</summary>
    public const string FrameOp = "frame";
    /// <summary>layout.relayout — full relayout triggered by a layout-invalidation bump or resize.</summary>
    public const string RelayoutOp = "relayout";

    // ── Counters (monotonic) ───────────────────────────────────────────────
    public const string FrameBudgetOverrun = "gui.frame.budget_overrun";

    // ── Gauges (sampled level) ──────────────────────────────────────────────
    /// <summary>End-to-end frame time on the host loop; the primary interactivity signal.</summary>
    public const string FrameTimeMs = "gui.frame.time_ms";

    // ── Process resource gauges (local machine usage for span correlation) ──
    // Emitted by ProcessResourceSampler on a fixed cadence. The daemon joins
    // these to each span's [start,end] window so a slow frame can be attributed
    // to CPU saturation or memory/GC pressure on the local computer.
    /// <summary>Process CPU utilization across all logical cores, 0..1.</summary>
    public const string ProcessCpuUtilization = "process.cpu.utilization";
    public const string ProcessCpuCores = "process.cpu.logical_cores";
    /// <summary>Resident working set in bytes.</summary>
    public const string ProcessMemoryWorkingSet = "process.memory.working_set";
    /// <summary>Managed (GC) heap size in bytes.</summary>
    public const string ProcessMemoryManaged = "process.memory.managed";
    public const string ProcessHeapBytes = "process.memory.gc_heap_bytes";
    public const string ProcessGcGen0 = "process.gc.gen0_collections";
    public const string ProcessGcGen1 = "process.gc.gen1_collections";
    public const string ProcessGcGen2 = "process.gc.gen2_collections";
    public const string ProcessThreads = "process.threads";

    /// <summary>
    /// The metric name prefix that identifies a local-machine resource sample.
    /// The daemon uses this to recognise which measurements feed correlation.
    /// </summary>
    public const string ProcessPrefix = "process.";
}
