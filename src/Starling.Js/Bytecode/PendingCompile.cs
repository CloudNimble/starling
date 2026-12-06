// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using Starling.Js.Parse;

namespace Starling.Js.Bytecode;

/// <summary>
/// Parses and compiles a classic script or a module on a background thread, so
/// the thread that runs the script finds the bytecode ready.
/// </summary>
/// <remarks>
/// <para>The work reads no realm: it parses through a
/// <see cref="ParsedSourceCache"/> and compiles to a <see cref="Chunk"/> that
/// no runtime has seen yet. <see cref="PendingCompile{T}.Take"/> hands that
/// result to one caller.</para>
/// <para>A source shorter than <see cref="MinBackgroundLength"/> is compiled
/// by the caller of <see cref="PendingCompile{T}.Take"/>, because a background
/// thread would cost more than the parse.</para>
/// </remarks>
public static class BackgroundCompile
{
    /// <summary>The shortest source compiled on a background thread.</summary>
    public const int MinBackgroundLength = 2048;

    /// <summary>Starts compiling <paramref name="source"/> as a classic script.</summary>
    /// <param name="cache">The cache that parses the source.</param>
    /// <param name="source">The script text.</param>
    /// <param name="name">The chunk name: the script's URL or a label.</param>
    /// <param name="cancellationToken">Stops work that has not started. A
    /// compile already running finishes and its result is dropped.</param>
    public static PendingCompile<Chunk> Script(
        ParsedSourceCache cache, string source, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(source);
        return Start(new PendingCompile<Chunk>(source, () => JsCompiler.Compile(cache.ParseScript(source), name), cancellationToken));
    }

    /// <summary>Starts compiling <paramref name="source"/> as a module.</summary>
    /// <param name="cache">The cache that parses the source.</param>
    /// <param name="source">The module text.</param>
    /// <param name="url">The module's URL.</param>
    /// <param name="cancellationToken">Stops work that has not started.</param>
    public static PendingCompile<ModuleCompilation> Module(
        ParsedSourceCache cache, string source, string url, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(source);
        return Start(new PendingCompile<ModuleCompilation>(source, () => JsCompiler.CompileModule(cache.ParseModule(source), url), cancellationToken));
    }

    private static PendingCompile<T> Start<T>(PendingCompile<T> pending)
        where T : class
    {
        if (pending.Source.Length >= MinBackgroundLength)
        {
            CompileThreads.Queue(pending.RunQueued);
        }

        return pending;
    }

    /// <summary>
    /// Threads with the stack of a worker, so deep nesting that the script's
    /// own thread could parse parses here too. The pool's threads have a
    /// smaller stack.
    /// </summary>
    private static class CompileThreads
    {
        private const int StackSize = 16 * 1024 * 1024;

        private static readonly BlockingCollection<Action> s_work = new(new ConcurrentQueue<Action>());
        private static readonly int s_maxThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 4);
        private static int s_threads;
        private static int s_idle;

        public static void Queue(Action work)
        {
            s_work.Add(work);
            if (Volatile.Read(ref s_idle) > 0)
            {
                return;
            }

            while (true)
            {
                var threads = Volatile.Read(ref s_threads);
                if (threads >= s_maxThreads)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref s_threads, threads + 1, threads) == threads)
                {
                    new Thread(Run, StackSize) { IsBackground = true, Name = "starling-js-compile" }.Start();
                    return;
                }
            }
        }

        private static void Run()
        {
            while (true)
            {
                Interlocked.Increment(ref s_idle);
                var work = s_work.Take();
                Interlocked.Decrement(ref s_idle);
                work();
            }
        }
    }
}

/// <summary>
/// The parse and compile of one source, started by <see cref="BackgroundCompile"/>.
/// </summary>
/// <typeparam name="T">A <see cref="Chunk"/> or a <see cref="ModuleCompilation"/>.</typeparam>
public sealed class PendingCompile<T>
    where T : class
{
    private enum State
    {
        Unset = 0,
        Queued,
        Running,
        Done,
    }

    private readonly Func<T> _compile;
    private readonly CancellationToken _cancellationToken;
    private readonly object _gate = new();
    private State _state = State.Queued;
    private T? _result;
    private ExceptionDispatchInfo? _error;

    internal PendingCompile(string source, Func<T> compile, CancellationToken cancellationToken)
    {
        Source = source;
        _compile = compile;
        _cancellationToken = cancellationToken;
    }

    /// <summary>The text being compiled. A caller that runs other text must not
    /// use the result.</summary>
    public string Source { get; }

    /// <summary>The compiled code. If the background thread has not started,
    /// this thread compiles; if it is compiling, this thread waits for it.
    /// Call it once: the result belongs to one runtime.</summary>
    /// <exception cref="JsParseException">The source does not parse or compile.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled
    /// before the compile started.</exception>
    public T Take()
    {
        lock (_gate)
        {
            if (_state == State.Queued)
            {
                _state = State.Running;
            }
            else
            {
                while (_state != State.Done)
                {
                    Monitor.Wait(_gate);
                }

                var result = _result;
                var error = _error;

                // The runtime owns the result now. A second call compiles again.
                _result = null;
                _error = null;
                _state = State.Running;

                // The background thread's stack is not this thread's. Deep
                // nesting decides on the stack of the thread that runs it.
                if (error?.SourceException is not JsParseException { IsNestingLimit: true })
                {
                    error?.Throw();
                    return result!;
                }
            }
        }

        _cancellationToken.ThrowIfCancellationRequested();
        return _compile();
    }

    /// <summary>Runs on a compile thread. Does nothing when the caller of
    /// <see cref="Take"/> got there first.</summary>
    internal void RunQueued()
    {
        lock (_gate)
        {
            if (_state != State.Queued)
            {
                return;
            }

            _state = State.Running;
        }

        T? result = null;
        ExceptionDispatchInfo? error = null;
        try
        {
            _cancellationToken.ThrowIfCancellationRequested();
            result = _compile();
        }
        catch (Exception ex)
        {
            // Held for the caller of Take, who would have seen it compiling there.
            error = ExceptionDispatchInfo.Capture(ex);
        }

        lock (_gate)
        {
            _result = result;
            _error = error;
            _state = State.Done;
            Monitor.PulseAll(_gate);
        }
    }
}
