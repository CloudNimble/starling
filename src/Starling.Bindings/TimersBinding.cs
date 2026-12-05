using WindowTimers = Starling.Js.Hosting.WindowTimers;
using Starling.Js.Runtime;
using Starling.Loop;

namespace Starling.Bindings;

/// <summary>
/// HTML §8.7 timer surface — installs <c>setTimeout</c>, <c>setInterval</c>,
/// <c>clearTimeout</c>, and <c>clearInterval</c> as global functions backed by
/// a <see cref="WebEventLoop"/>.
/// </summary>
/// <remarks>
/// <para><b>One-shot semantics.</b> <see cref="WebEventLoop.SetTimeout"/> is a
/// one-shot scheduler. Intervals chain themselves by enqueuing a fresh timer
/// after each fire; the original id returned to JS stays stable, and an
/// internal <see cref="WindowTimers"/> map tracks the most recent loop-side
/// timer id so <c>clearInterval</c> can stop the chain.</para>
///
/// <para><b>Microtasks.</b> After each timer callback runs we drain
/// microtasks via <see cref="JsRuntime.DrainMicrotasks"/> so promise
/// reactions queued from inside the timer settle before control returns to
/// the loop — the same pattern <see cref="JsVm.Run"/> uses at the bottom of
/// every top-level script execution.</para>
///
/// <para><b>Error routing.</b> If a timer handler throws, the engine reports
/// the exception (an <c>error</c> event at the global, then the console unless
/// canceled) rather than propagating it to the host. The loop continues
/// running so subsequent timers still fire.</para>
///
/// <para><b>Divergence from WHATWG.</b> Per spec, a non-callable
/// <c>handler</c> is coerced to a string and evaluated; we throw
/// <see cref="JsThrow"/> with a TypeError to match Node-flavored semantics.
/// Document this divergence in the page-init handoff once we encounter
/// real-world reliance on the string-eval form.</para>
/// </remarks>
public static class TimersBinding
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsRealm, WindowTimers> RealmTimers = [];

    /// <summary>Run <paramref name="task"/> from the realm's timer list after <paramref name="delayMs"/>, on the
    /// same clock as <c>setTimeout</c>. Returns false when no event loop drives the realm.</summary>
    internal static bool TrySetTimeout(JsRealm realm, Action task, int delayMs)
    {
        if (!RealmTimers.TryGetValue(realm, out var timers))
        {
            return false;
        }

        timers.SetTimeout(task, delayMs);
        return true;
    }

    public static void Install(JsRuntime runtime, WebEventLoop loop)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(loop);

        var realm = runtime.Realm;
        var timers = new WindowTimers(loop);
        RealmTimers.AddOrUpdate(realm, timers);

        // ---- setTimeout(handler, delay?, ...args) --------------------------
        var setTimeout = new JsNativeFunction(realm, "setTimeout", 1, (_, args) =>
        {
            var (handler, delay, fwdArgs) = ParseTimerArgs(realm, args);
            var id = timers.SetTimeout(() => InvokeHandler(runtime, handler, fwdArgs, TimerPrefix), delay);
            return JsValue.Number(id);
        }, isConstructor: false);

        // ---- setInterval(handler, delay?, ...args) -------------------------
        var setInterval = new JsNativeFunction(realm, "setInterval", 1, (_, args) =>
        {
            var (handler, delay, fwdArgs) = ParseTimerArgs(realm, args);
            return JsValue.Number(timers.SetInterval(() => InvokeHandler(runtime, handler, fwdArgs, TimerPrefix), delay));
        }, isConstructor: false);

        // ---- clearTimeout(id) ---------------------------------------------
        JsValue Clear(JsValue _, JsValue[] args)
        {
            if (TryCoerceId(args, out var id))
            {
                timers.Clear(id);
            }
            return JsValue.Undefined;
        }

        // ---- queueMicrotask(callback) — HTML §8.5 ---------------------------
        // Enqueues directly on the realm's microtask queue (not the timer
        // wheel): the callback runs at the current drain, before any timer.
        var queueMicrotask = new JsNativeFunction(realm, "queueMicrotask", 1, (_, args) =>
        {
            var cb = args.Length > 0 ? args[0] : JsValue.Undefined;
            if (!AbstractOperations.IsCallable(cb))
            {
                throw new JsThrow(realm.NewTypeError("queueMicrotask callback is not callable"));
            }

            realm.Microtasks.Enqueue(() => InvokeHandler(runtime, cb, Array.Empty<JsValue>(), "Uncaught"));
            return JsValue.Undefined;
        }, isConstructor: false);

        DefineGlobal(realm, "setTimeout", setTimeout);
        DefineGlobal(realm, "setInterval", setInterval);
        DefineGlobal(realm, "clearTimeout", new JsNativeFunction(realm, "clearTimeout", 1, Clear, isConstructor: false));
        DefineGlobal(realm, "clearInterval", new JsNativeFunction(realm, "clearInterval", 1, Clear, isConstructor: false));
        DefineGlobal(realm, "queueMicrotask", queueMicrotask);

        // Performance observer tasks run on this loop, so a pending delivery
        // keeps the page pump alive like any other task.
        PerformanceBinding.UseTaskQueue(realm, task => loop.SetTimeout(task, 0));
        AbortBinding.UseTimers(realm, loop.SetTimeout);
    }

    private static void DefineGlobal(JsRealm realm, string name, JsNativeFunction fn)
    {
        realm.GlobalObject.DefineOwnProperty(name,
            PropertyDescriptor.Data(JsValue.Object(fn), writable: true, enumerable: false, configurable: true));
    }

    private static (JsValue Handler, int Delay, JsValue[] Args) ParseTimerArgs(JsRealm realm, JsValue[] args)
    {
        var handler = args.Length > 0 ? args[0] : JsValue.Undefined;
        if (!AbstractOperations.IsCallable(handler))
        {
            throw new JsThrow(realm.NewTypeError("Timer handler is not callable"));
        }

        var delay = 0;
        if (args.Length > 1)
        {
            var d = JsValue.ToNumber(args[1]);
            if (double.IsNaN(d) || d < 0)
            {
                delay = 0;
            }
            else if (d > int.MaxValue)
            {
                delay = int.MaxValue;
            }
            else
            {
                delay = (int)d;
            }
        }

        JsValue[] forwarded;
        if (args.Length > 2)
        {
            forwarded = new JsValue[args.Length - 2];
            Array.Copy(args, 2, forwarded, 0, forwarded.Length);
        }
        else
        {
            forwarded = Array.Empty<JsValue>();
        }

        return (handler, delay, forwarded);
    }

    internal static bool TryCoerceId(JsValue[] args, out int id)
    {
        id = 0;
        if (args.Length == 0)
        {
            return false;
        }

        var n = JsValue.ToNumber(args[0]);
        if (double.IsNaN(n) || double.IsInfinity(n))
        {
            return false;
        }

        if (n < int.MinValue || n > int.MaxValue)
        {
            return false;
        }

        id = (int)n;
        return true;
    }

    private const string TimerPrefix = "Uncaught (in timer)";

    private static void InvokeHandler(JsRuntime runtime, JsValue handler, JsValue[] args, string consolePrefix)
    {
        var realm = runtime.Realm;
        // WithActiveVm publishes realm.ActiveVm for the duration of the body
        // (and the trailing microtask drain), so Promise reactions and other
        // intrinsics that depend on ActiveVm can dispatch JS callables.
        runtime.WithActiveVm(() =>
        {
            try
            {
                InvokeViaVm(realm.ActiveVm, handler, args);
            }
            catch (JsThrow ex)
            {
                ErrorReporting.Report(realm, ex.Value, ex, consolePrefix);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                realm.ConsoleSink(ConsoleLevel.Error, $"{consolePrefix} {ex.Message}");
            }
        });
    }

    /// <summary>Dispatch through the VM when possible so JsRealm.ActiveVm is
    /// republished for the duration of the call (Promise reactions, etc. need
    /// it). For JsFunction handlers we call <see cref="JsVm.CallFunction"/>
    /// directly — that path enters Run, which publishes ActiveVm. For native
    /// or bound functions we fall through to AbstractOperations.Call.</summary>
    private static void InvokeViaVm(JsVm? vm, JsValue handler, JsValue[] args)
    {
        if (vm is not null && handler.IsObject && handler.AsObject is JsFunction fn)
        {
            vm.CallFunction(fn, JsValue.Undefined, args);
            return;
        }
        AbstractOperations.Call(vm, handler, JsValue.Undefined, args);
    }

}
