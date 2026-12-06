// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Modules;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Js.Tests.Modules;

/// <summary>
/// How <see cref="ModuleLoader"/> fetches a module graph. The host serves
/// modules from memory and can hold a fetch at a gate, so a test decides which
/// fetches overlap and in which order they finish. Each module calls
/// <c>report(name)</c> when it evaluates.
/// </summary>
[TestClass]
public sealed class ModuleGraphFetchTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public void Sibling_imports_are_fetched_concurrently()
    {
        var graph = new Graph
        {
            ["main"] = "import 'a'; import 'b'; import 'c'; report('main');",
            ["a"] = "report('a');",
            ["b"] = "report('b');",
            ["c"] = "report('c');",
        };
        graph.Host.HoldUntilAllStarted("a", "b", "c");

        graph.Load("main");

        graph.Reported.Should().Equal("a", "b", "c", "main");
        graph.Host.Fetched.Should().BeEquivalentTo("main", "a", "b", "c");
    }

    [TestMethod]
    public void Dynamic_import_fetches_the_siblings_of_its_graph_concurrently()
    {
        var graph = new Graph
        {
            ["main"] = "import('lazy').then(ns => report('got ' + ns.default));",
            ["lazy"] = "import 'a'; import 'b'; report('lazy'); export default 'lazy';",
            ["a"] = "report('a');",
            ["b"] = "report('b');",
        };
        graph.Host.HoldUntilAllStarted("a", "b");

        graph.Load("main");

        graph.Reported.Should().Equal("a", "b", "lazy", "got lazy");
        graph.Host.Fetched.Should().BeEquivalentTo("main", "lazy", "a", "b");
    }

    [TestMethod]
    public void A_module_shared_by_two_importers_is_fetched_once()
    {
        var graph = new Graph
        {
            ["main"] = "import 'left'; import 'right'; report('main');",
            ["left"] = "import 'shared'; report('left');",
            ["right"] = "import 'shared'; report('right');",
            ["shared"] = "report('shared');",
        };
        graph.Host.HoldUntilAllStarted("left", "right");

        graph.Load("main");

        graph.Reported.Should().Equal("shared", "left", "right", "main");
        graph.Host.Fetched.Should().BeEquivalentTo("main", "left", "right", "shared");
    }

    [TestMethod]
    [DataRow("deep", "right")]
    [DataRow("right", "deep")]
    public async Task Evaluation_order_does_not_depend_on_which_fetch_finishes_last(string last, string before)
    {
        var graph = new Graph
        {
            ["main"] = "import 'left'; import 'right'; report('main');",
            ["left"] = "import 'deep'; report('left');",
            ["right"] = "report('right');",
            ["deep"] = "report('deep');",
        };
        var gate = graph.Host.Hold(last);

        var load = Task.Run(() => graph.Load("main"));
        await graph.Host.Finished(before).WaitAsync(s_timeout);
        gate.Open();
        await load.WaitAsync(s_timeout);

        graph.Reported.Should().Equal("deep", "left", "right", "main");
    }

    [TestMethod]
    public void A_cycle_loads_each_module_once()
    {
        var graph = new Graph
        {
            ["main"] = "import 'a'; report('main');",
            ["a"] = "import 'b'; report('a');",
            ["b"] = "import 'a'; import 'c'; report('b');",
            ["c"] = "import 'main'; report('c');",
        };

        graph.Load("main");

        graph.Reported.Should().Equal("c", "b", "a", "main");
        graph.Host.Fetched.Should().BeEquivalentTo("main", "a", "b", "c");
    }

    [TestMethod]
    public void Json_and_bytes_imports_are_fetched_with_the_rest_of_the_graph()
    {
        var graph = new Graph
        {
            ["main"] = """
                import data from 'data.json' with { type: 'json' };
                import blob from 'blob.bin' with { type: 'bytes' };
                import 'a';
                report(data.name + ':' + Array.from(blob).join(','));
                """,
            ["data.json"] = """{"name":"json"}""",
            ["a"] = "report('a');",
        };
        graph.Host.Bytes["blob.bin"] = [1, 2, 255];
        graph.Host.HoldUntilAllStarted("data.json", "bytes:blob.bin", "a");

        graph.Load("main");

        graph.Reported.Should().Equal("a", "json:1,2,255");
        graph.Host.Fetched.Should().BeEquivalentTo("main", "data.json", "bytes:blob.bin", "a");
    }

    [TestMethod]
    public void A_failed_fetch_throws_a_type_error_for_that_module_and_evaluates_nothing()
    {
        var graph = new Graph
        {
            ["main"] = "import 'ok'; import 'missing'; report('main');",
            ["ok"] = "report('ok');",
        };
        graph.Host.Unavailable.Add("missing");

        var load = () => graph.Load("main");

        Graph.DescribeError(load.Should().Throw<JsThrow>().Which)
            .Should().Be("TypeError: Failed to fetch module: missing");
        graph.Reported.Should().BeEmpty();
    }

    [TestMethod]
    public async Task The_first_failed_import_in_source_order_is_reported_when_a_later_one_fails_first()
    {
        var graph = new Graph
        {
            ["main"] = "import 'first'; import 'second'; report('main');",
        };
        graph.Host.Unavailable.Add("first");
        graph.Host.Unavailable.Add("second");
        var gate = graph.Host.Hold("first");

        var load = Task.Run(() => graph.Load("main"));
        await graph.Host.Finished("second").WaitAsync(s_timeout);
        gate.Open();
        var act = () => load.WaitAsync(s_timeout);

        Graph.DescribeError((await act.Should().ThrowAsync<JsThrow>()).Which)
            .Should().Be("TypeError: Failed to fetch module: first");
    }

    [TestMethod]
    public void A_module_beside_a_failed_fetch_loads_later_without_a_second_fetch()
    {
        var graph = new Graph
        {
            ["main"] = "import 'missing'; import 'ok'; report('main');",
            ["ok"] = "report('ok');",
        };
        graph.Host.Unavailable.Add("missing");
        var load = () => graph.Load("main");
        load.Should().Throw<JsThrow>();

        graph.Load("ok");

        graph.Reported.Should().Equal("ok");
        graph.Host.Fetched.Count(url => url == "ok").Should().Be(1);
    }

    [TestMethod]
    public void A_failed_fetch_is_tried_again_by_the_next_import()
    {
        var graph = new Graph
        {
            ["main"] = "import 'late'; report('main');",
        };
        graph.Host.Unavailable.Add("late");
        var load = () => graph.Load("main");
        load.Should().Throw<JsThrow>();
        graph.Host.Unavailable.Remove("late");
        graph.Host.Modules["late"] = "report('late');";

        graph.Load("main");

        graph.Reported.Should().Equal("late", "main");
    }

    [TestMethod]
    public void A_module_that_fails_to_parse_throws_the_parse_error()
    {
        var graph = new Graph
        {
            ["main"] = "import 'ok'; import 'broken'; report('main');",
            ["ok"] = "report('ok');",
            ["broken"] = "export const = ;",
        };

        var load = () => graph.Load("main");

        load.Should().Throw<JsParseException>();
        graph.Reported.Should().BeEmpty();
    }

    [TestMethod]
    public void An_exception_from_a_host_fetch_propagates_out_of_the_load()
    {
        var graph = new Graph
        {
            ["main"] = "import 'a'; import 'faulty'; report('main');",
            ["a"] = "report('a');",
        };
        graph.Host.Faults["faulty"] = new InvalidOperationException("host fault");

        var load = () => graph.Load("main");

        load.Should().Throw<InvalidOperationException>().WithMessage("host fault");
        graph.Reported.Should().BeEmpty();
    }

    [TestMethod]
    public async Task Cancelling_the_runtime_mid_graph_cancels_the_load_and_its_pending_fetches()
    {
        using var cancellation = new CancellationTokenSource();
        var graph = new Graph
        {
            ["main"] = "import 'a'; import 'b'; report('main');",
            ["a"] = "report('a');",
            ["b"] = "report('b');",
        };
        graph.Runtime.AbortToken = cancellation.Token;
        graph.Host.Hold("a");
        graph.Host.Hold("b");

        var load = Task.Run(() => graph.Load("main"));
        await graph.Host.Started("a").WaitAsync(s_timeout);
        await graph.Host.Started("b").WaitAsync(s_timeout);
        cancellation.Cancel();
        var act = () => load.WaitAsync(s_timeout);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await graph.Host.Finished("a").WaitAsync(s_timeout);
        await graph.Host.Finished("b").WaitAsync(s_timeout);
        graph.Host.Cancelled.Should().BeEquivalentTo("a", "b");
        graph.Reported.Should().BeEmpty();
    }

    [TestMethod]
    public void A_load_after_a_cancelled_load_fetches_a_module_that_had_failed()
    {
        // The loader takes results in the order they finish, so it has seen
        // the failure of 'late' before it parses 'mid' and starts 'trigger'.
        using var cancellation = new CancellationTokenSource();
        var graph = new Graph
        {
            ["main"] = "import 'late'; import 'mid'; report('main');",
            ["mid"] = "import 'trigger'; report('mid');",
            ["trigger"] = "report('trigger');",
        };
        graph.Runtime.AbortToken = cancellation.Token;
        graph.Host.Unavailable.Add("late");
        graph.Host.OnStart["trigger"] = cancellation.Cancel;
        var cancelled = () => graph.Load("main");
        cancelled.Should().Throw<OperationCanceledException>();
        graph.Runtime.AbortToken = CancellationToken.None;
        graph.Host.OnStart.Clear();
        graph.Host.Unavailable.Remove("late");
        graph.Host.Modules["late"] = "report('late');";

        graph.Load("main");

        graph.Reported.Should().Equal("late", "trigger", "mid", "main");
    }

    /// <summary>A runtime, a loader and a <see cref="GatedHost"/>. The indexer
    /// adds a module source by specifier.</summary>
    private sealed class Graph
    {
        private readonly ModuleLoader _loader;
        private readonly List<string> _reported = [];

        public Graph()
        {
            Runtime.RegisterGlobal("report", args =>
            {
                _reported.Add(args[0].AsString);
                return JsValue.Undefined;
            });
            _loader = new ModuleLoader(Runtime, Host);
        }

        public JsRuntime Runtime { get; } = new();

        public GatedHost Host { get; } = new();

        /// <summary>Every value passed to <c>report()</c>, in order.</summary>
        public IReadOnlyList<string> Reported => _reported;

        public string this[string specifier]
        {
            set => Host.Modules[specifier] = value;
        }

        public void Load(string entry) => Runtime.WithActiveVm(() => _loader.LoadAndEvaluate(entry));

        public static string DescribeError(JsThrow thrown)
        {
            var error = thrown.Value.AsObject;
            return error.Get("name").AsString + ": " + error.Get("message").AsString;
        }
    }

    /// <summary>A gate that one held fetch waits at.</summary>
    private sealed class Gate
    {
        private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Opened => _opened.Task;

        public void Open() => _opened.TrySetResult();
    }

    /// <summary>
    /// Identity resolution over in-memory modules. A fetch is named by its URL,
    /// or by <c>bytes:</c> and its URL for a bytes fetch. A held fetch fails
    /// with a <see cref="TimeoutException"/> when its gate does not open.
    /// </summary>
    private sealed class GatedHost : IModuleHost
    {
        private readonly Lock _sync = new();
        private readonly List<string> _fetched = [];
        private readonly List<string> _cancelled = [];
        private readonly Dictionary<string, Gate> _gates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource> _started = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource> _finished = new(StringComparer.Ordinal);

        public Dictionary<string, string> Modules { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, byte[]> Bytes { get; } = new(StringComparer.Ordinal);

        /// <summary>Specifiers that resolve but whose fetch returns null.</summary>
        public HashSet<string> Unavailable { get; } = new(StringComparer.Ordinal);

        /// <summary>Specifiers that resolve but whose fetch throws.</summary>
        public Dictionary<string, Exception> Faults { get; } = new(StringComparer.Ordinal);

        /// <summary>Runs on the loader's thread when the named fetch starts.</summary>
        public Dictionary<string, Action> OnStart { get; } = new(StringComparer.Ordinal);

        public IReadOnlyList<string> Fetched
        {
            get
            {
                lock (_sync)
                {
                    return [.. _fetched];
                }
            }
        }

        /// <summary>The fetches that ended because their token was cancelled.</summary>
        public IReadOnlyList<string> Cancelled
        {
            get
            {
                lock (_sync)
                {
                    return [.. _cancelled];
                }
            }
        }

        public Gate Hold(string fetch)
        {
            var gate = new Gate();
            _gates[fetch] = gate;
            return gate;
        }

        /// <summary>Holds each of <paramref name="fetches"/> until the loader
        /// has started all of them. A loader that fetches them one at a time
        /// never opens the gate.</summary>
        public void HoldUntilAllStarted(params string[] fetches)
        {
            var gate = new Gate();
            foreach (var fetch in fetches)
            {
                _gates[fetch] = gate;
            }

            Task.WhenAll(fetches.Select(Started)).ContinueWith(_ => gate.Open(), TaskScheduler.Default);
        }

        public Task Started(string fetch) => Signal(_started, fetch).Task;

        public Task Finished(string fetch) => Signal(_finished, fetch).Task;

        public string? Resolve(string specifier, string? referrer) =>
            Modules.ContainsKey(specifier) || Bytes.ContainsKey(specifier)
                || Unavailable.Contains(specifier) || Faults.ContainsKey(specifier)
                ? specifier
                : null;

        public async Task<string?> FetchSourceAsync(string resolvedUrl, ModuleType type, CancellationToken cancellationToken)
        {
            await PassGateAsync(resolvedUrl, cancellationToken).ConfigureAwait(false);
            return Modules.GetValueOrDefault(resolvedUrl);
        }

        public async Task<byte[]?> FetchBytesAsync(string resolvedUrl, CancellationToken cancellationToken)
        {
            await PassGateAsync("bytes:" + resolvedUrl, cancellationToken).ConfigureAwait(false);
            return Bytes.GetValueOrDefault(resolvedUrl);
        }

        private async Task PassGateAsync(string fetch, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                _fetched.Add(fetch);
            }

            Signal(_started, fetch).TrySetResult();
            if (OnStart.TryGetValue(fetch, out var onStart))
            {
                onStart();
            }

            try
            {
                if (_gates.TryGetValue(fetch, out var gate))
                {
                    await gate.Opened.WaitAsync(s_timeout, cancellationToken).ConfigureAwait(false);
                }

                if (Faults.TryGetValue(fetch, out var fault))
                {
                    throw fault;
                }
            }
            catch (OperationCanceledException)
            {
                lock (_sync)
                {
                    _cancelled.Add(fetch);
                }

                throw;
            }
            finally
            {
                Signal(_finished, fetch).TrySetResult();
            }
        }

        private TaskCompletionSource Signal(Dictionary<string, TaskCompletionSource> signals, string fetch)
        {
            lock (_sync)
            {
                if (!signals.TryGetValue(fetch, out var signal))
                {
                    signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    signals[fetch] = signal;
                }

                return signal;
            }
        }
    }
}
