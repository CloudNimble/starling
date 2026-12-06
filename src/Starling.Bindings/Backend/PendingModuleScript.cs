// SPDX-License-Identifier: Apache-2.0
using Starling.Js.Modules;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Bindings.Backend;

/// <summary>The entry of a module script's graph.</summary>
internal abstract record ModuleEntry
{
    private ModuleEntry()
    {
    }

    /// <summary>An inline module, whose imports resolve against <paramref name="BaseUrl"/>,
    /// the document base URL when the script was prepared.</summary>
    public sealed record Inline(StarlingUrl BaseUrl, string Source) : ModuleEntry;

    /// <summary>An external module at <paramref name="Url"/>, whose fetch
    /// <paramref name="Source"/> may still be on the network. A null result
    /// means the fetch failed.</summary>
    public sealed record External(StarlingUrl Url, Task<string?> Source) : ModuleEntry;
}

/// <summary>A module script whose graph is being fetched.</summary>
internal sealed class PendingModuleScript(ModuleScriptGraph graph, Action<ModuleScriptGraph> run)
{
    /// <summary>Completes on the loop thread once nothing in the graph is left
    /// to fetch, so the script is ready to run.</summary>
    public Task Ready => graph.Loaded;

    public ModuleScriptGraph Graph => graph;

    /// <summary>HTML "execute the script element": runs the graph, or fires
    /// <c>error</c> when a module in it could not be fetched.</summary>
    /// <exception cref="InvalidOperationException">The graph has not loaded.</exception>
    public void Run() => run(graph);
}
