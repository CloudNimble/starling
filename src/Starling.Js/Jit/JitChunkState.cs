// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Bytecode;
using Starling.Js.Runtime;

namespace Starling.Js.Jit;

/// <summary>Runs a compiled loop region from its header. Returns the bytecode
/// offset where the interpreter resumes, after writing the live operand stack
/// to <see cref="CallFrame.Stack"/> and <see cref="CallFrame.Sp"/>.
/// <paramref name="backEdges"/> receives the number of loop back-edges taken.</summary>
internal delegate int CompiledLoopBody(JsVm vm, CallFrame frame, ref int backEdges);

/// <summary>How a loop region runs.</summary>
internal abstract class LoopTier
{
    /// <summary>Counting back-edges in the interpreter.</summary>
    public static LoopTier Interpreted { get; } = new Marker();

    /// <summary>Interpreter only for the rest of the chunk's life.</summary>
    public static LoopTier Disabled { get; } = new Marker();

    private sealed class Marker : LoopTier;
}

/// <summary>Compiled code for a loop region. It holds only offsets, constants
/// and cache ids of its chunk, so any realm or VM that runs the chunk can run it.</summary>
internal sealed class CompiledLoop(CompiledLoopBody body, int entrySp, int end) : LoopTier
{
    public CompiledLoopBody Body { get; } = body;

    /// <summary>The interpreter's operand-stack depth at the loop header that
    /// the code was compiled for. Other depths stay in the interpreter.</summary>
    public int EntrySp { get; } = entrySp;

    /// <summary>Exclusive end offset of the region: the end of its furthest back-edge.</summary>
    public int End { get; } = end;
}

/// <summary>A loop of a chunk, keyed by its header offset (the back-edge target).</summary>
internal sealed class JitRegion(int header)
{
    /// <summary>Compiles a region at most this often; a later back-edge to the
    /// same header past <see cref="CompiledLoop.End"/> recompiles it wider.</summary>
    public const int MaxCompilations = 3;

    /// <summary>Consecutive entries that took no back-edge before the region
    /// stops entering compiled code.</summary>
    public const int MaxEmptyEntries = 8;

    public int Header { get; } = header;

    public LoopTier Tier { get; set; } = LoopTier.Interpreted;

    /// <summary>Back-edges counted while the region runs in the interpreter.</summary>
    public int BackEdges { get; set; }

    public int Compilations { get; set; }

    /// <summary>Entries into compiled code, for diagnostics and tests.</summary>
    public int Entries { get; set; }

    public int EmptyEntries { get; set; }
}

/// <summary>Per-chunk JIT state: one <see cref="JitRegion"/> per loop header
/// that has run a back-edge. Chunks may run on several threads, so the region
/// list is copied on write.</summary>
internal sealed class JitChunkState
{
    private readonly Lock _gate = new();
    private JitRegion[] _regions = [];

    public IReadOnlyList<JitRegion> Regions => Volatile.Read(ref _regions);

    public static JitChunkState For(Chunk chunk)
    {
        if (chunk.JitState is { } state)
        {
            return state;
        }

        var created = new JitChunkState();
        return Interlocked.CompareExchange(ref chunk.JitState, created, null) ?? created;
    }

    public JitRegion GetOrAdd(int header)
    {
        var region = Find(Volatile.Read(ref _regions), header);
        if (region is not null)
        {
            return region;
        }

        lock (_gate)
        {
            var regions = _regions;
            region = Find(regions, header);
            if (region is not null)
            {
                return region;
            }

            region = new JitRegion(header);
            var grown = new JitRegion[regions.Length + 1];
            regions.CopyTo(grown, 0);
            grown[^1] = region;
            Volatile.Write(ref _regions, grown);
            return region;
        }
    }

    private static JitRegion? Find(JitRegion[] regions, int header)
    {
        foreach (var region in regions)
        {
            if (region.Header == header)
            {
                return region;
            }
        }

        return null;
    }
}
