// SPDX-License-Identifier: Apache-2.0
using System.Runtime.ExceptionServices;
using Starling.Js.Bytecode;
using Starling.Js.Runtime;

namespace Starling.Js.Modules;

public sealed partial class ModuleLoader
{
    /// <summary>The failure of each module that the graph load in progress
    /// could not fetch or parse. <see cref="LoadModule(ModuleKey)"/> rethrows
    /// an entry when the load reaches that module, so the error that surfaces
    /// is the first one in import order, not the first fetch to fail. The
    /// entries do not outlive the load: a later import fetches again.</summary>
    private readonly Dictionary<ModuleKey, ExceptionDispatchInfo> _loadFailures = new();

    /// <summary>The modules the last <see cref="FetchGraph"/> could not
    /// fetch, as opposed to ones it fetched but could not parse.</summary>
    private readonly HashSet<ModuleKey> _unfetched = new();

    /// <summary>HTML §8.1.4.2 "fetch a module script graph" for a script
    /// element. Fetches the graph rooted at the registered or absolute
    /// <paramref name="url"/> and returns false when a module in it cannot be
    /// fetched. A module that does not parse leaves the result true. Its
    /// error surfaces when the graph is evaluated.</summary>
    public bool FetchScriptGraph(string url)
    {
        try
        {
            FetchGraph(new ModuleKey(url, ModuleType.JavaScript), withDependencies: true);
            return _unfetched.Count == 0;
        }
        finally
        {
            _loadFailures.Clear();
            _unfetched.Clear();
        }
    }

    /// <summary>Fetches, parses and registers <paramref name="root"/> and,
    /// with <paramref name="withDependencies"/>, every module its static
    /// imports reach. The host fetches run concurrently and this thread waits
    /// for them; parsing and registration stay on this thread. A module that
    /// fails goes to <see cref="_loadFailures"/> instead of throwing.</summary>
    /// <exception cref="OperationCanceledException">The runtime's abort token
    /// was cancelled. Fetches still pending are cancelled too.</exception>
    private void FetchGraph(ModuleKey root, bool withDependencies)
    {
        _unfetched.Clear();
        var abortToken = _runtime.AbortToken;
        using var fetchCancellation = CancellationTokenSource.CreateLinkedTokenSource(abortToken);
        var fetch = new GraphFetch(this, fetchCancellation.Token);
        try
        {
            fetch.Request(root, withDependencies);
            while (fetch.TryTakeCompleted(abortToken, out var key, out var task))
            {
                fetch.Complete(key, task);
            }

            abortToken.ThrowIfCancellationRequested();
        }
        catch
        {
            // No walk follows an abandoned fetch, so nothing would consume
            // these and the next load would rethrow them without fetching.
            _loadFailures.Clear();
            throw;
        }
        finally
        {
            // Only an abnormal exit leaves fetches pending. Their results are
            // no longer wanted, so stop them.
            fetchCancellation.Cancel();
        }
    }

    private async Task<ModuleContent> FetchContentAsync(ModuleKey key, CancellationToken cancellationToken)
    {
        if (key.Type == ModuleType.Bytes)
        {
            var bytes = await _host.FetchBytesAsync(key.Url, cancellationToken).ConfigureAwait(false);
            return bytes is null ? new ModuleContent.Unavailable() : new ModuleContent.Bytes(bytes);
        }

        var cache = _runtime.SourceCache;
        var source = await _host.FetchSourceAsync(key.Url, cancellationToken).ConfigureAwait(false);
        if (source is null)
        {
            return new ModuleContent.Unavailable();
        }

        // A JavaScript module parses and compiles while the rest of the graph
        // is fetched. A source that does not parse throws when the loader
        // takes it, as a parse on this thread would.
        return key.Type == ModuleType.JavaScript
            ? new ModuleContent.Script(BackgroundCompile.Module(cache, source, key.Url, cancellationToken))
            : new ModuleContent.Text(source);
    }

    /// <summary>The state of one <see cref="FetchGraph"/> call. Every member
    /// runs on the loader's thread except the continuation that posts a
    /// finished fetch to <see cref="_completed"/>.</summary>
    private sealed class GraphFetch(ModuleLoader loader, CancellationToken fetchToken)
    {
        private readonly HashSet<ModuleKey> _started = new();

        /// <summary>Modules whose dependencies are wanted once they load. A
        /// module requested only in the source phase is not in this set.</summary>
        private readonly HashSet<ModuleKey> _withDependencies = new();

        private readonly HashSet<ModuleRecord> _expanded = new();

        /// <summary>Finished fetches, guarded by its own monitor.</summary>
        private readonly Queue<(ModuleKey Key, Task<ModuleContent> Task)> _completed = new();

        private int _pending;

        public void Request(ModuleKey key, bool withDependencies)
        {
            if (loader._registry.TryGetValue(key, out var registered))
            {
                if (withDependencies)
                {
                    RequestDependencies(registered);
                }

                return;
            }

            if (withDependencies)
            {
                _withDependencies.Add(key);
            }

            if (loader._loadFailures.ContainsKey(key) || !_started.Add(key))
            {
                return;
            }

            _pending++;
            var task = loader.FetchContentAsync(key, fetchToken);
            if (task.IsCompleted)
            {
                Post(key, task);
                return;
            }

            task.ContinueWith(
                finished => Post(key, finished),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private void Post(ModuleKey key, Task<ModuleContent> task)
        {
            // Reading the exception marks it observed, for a fetch that the
            // load stops waiting for before it takes the result.
            _ = task.Exception;
            lock (_completed)
            {
                _completed.Enqueue((key, task));
                Monitor.PulseAll(_completed);
            }
        }

        /// <summary>Waits for the next finished fetch. Returns false when no
        /// fetch is pending.</summary>
        public bool TryTakeCompleted(CancellationToken abortToken, out ModuleKey key, out Task<ModuleContent> task)
        {
            if (_pending == 0)
            {
                key = default;
                task = null!;
                return false;
            }

            using var wake = abortToken.UnsafeRegister(
                static state =>
                {
                    lock (state!)
                    {
                        Monitor.PulseAll(state);
                    }
                },
                _completed);
            lock (_completed)
            {
                while (_completed.Count == 0)
                {
                    abortToken.ThrowIfCancellationRequested();
                    Monitor.Wait(_completed);
                }

                (key, task) = _completed.Dequeue();
            }

            abortToken.ThrowIfCancellationRequested();
            _pending--;
            return true;
        }

        public void Complete(ModuleKey key, Task<ModuleContent> task)
        {
            if (!task.IsCompletedSuccessfully || task.Result is ModuleContent.Unavailable)
            {
                loader._unfetched.Add(key);
            }

            ModuleRecord record;
            try
            {
                // The task has finished, so this reads its result or rethrows
                // the host's exception without waiting.
                record = loader.CreateModule(key, task.GetAwaiter().GetResult());
            }
            catch (Exception ex)
            {
                loader._loadFailures[key] = ExceptionDispatchInfo.Capture(ex);
                return;
            }

            loader._registry[key] = record;
            if (_withDependencies.Contains(key))
            {
                RequestDependencies(record);
            }
        }

        /// <summary>Requests what <see cref="LoadDependencies"/> will load for
        /// <paramref name="record"/>, and stops where that walk will throw.</summary>
        private void RequestDependencies(ModuleRecord record)
        {
            if (record.Status != ModuleStatus.Unlinked || !_expanded.Add(record))
            {
                return;
            }

            foreach (var dep in record.RequestedModules)
            {
                ModuleType type;
                string? url;
                try
                {
                    type = loader.ModuleTypeFor(dep.Attributes);
                    url = loader._host.Resolve(dep.Specifier, record.Url);
                }
                catch (JsThrow)
                {
                    return;
                }

                if (url is null)
                {
                    return;
                }

                Request(new ModuleKey(url, type), dep.Phase != Ast.ImportPhase.Source);
            }
        }
    }
}

/// <summary>What a host fetch produced for one module.</summary>
internal abstract record ModuleContent
{
    private ModuleContent()
    {
    }

    public sealed record Text(string Source) : ModuleContent;

    /// <summary>A JavaScript module's source and its compile, which may still run.</summary>
    public sealed record Script(PendingCompile<ModuleCompilation> Compile) : ModuleContent;

    public sealed record Bytes(byte[] Data) : ModuleContent;

    /// <summary>The host has no such module.</summary>
    public sealed record Unavailable : ModuleContent;
}
