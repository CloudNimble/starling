// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Starling.Bindings.Backend;
using Starling.Dom.Events;
using Starling.Js.Parse;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>Host event behind an <c>ErrorEvent</c> wrapper.</summary>
internal sealed class ErrorEventHost(string type, EventInit init) : Event(type, init)
{
    public string Message { get; init; } = "";
    public string Filename { get; init; } = "";
    public uint Lineno { get; init; }
    public uint Colno { get; init; }
    public JsValue Error { get; init; } = JsValue.Undefined;
}

/// <summary>The fields of an <c>ErrorEvent</c> without its realm-bound
/// <c>error</c> value, so a worker can send them to its owner.</summary>
internal sealed record ErrorInfo(string Message, string Filename, uint Lineno, uint Colno);

/// <summary>Host event behind a <c>PromiseRejectionEvent</c> wrapper.</summary>
internal sealed class PromiseRejectionEventHost(string type, EventInit init, JsObject promise, JsValue reason) : Event(type, init)
{
    public JsObject Promise { get; } = promise;
    public JsValue Reason { get; } = reason;
}

/// <summary>
/// HTML §8.1.4.6 "report an exception" and §8.1.4.7 unhandled promise
/// rejections: errors reach the global object as <c>ErrorEvent</c> and
/// <c>PromiseRejectionEvent</c> events before the console sees them.
/// </summary>
internal static class ErrorReporting
{
    private sealed class RealmState(JsObject errorEventPrototype, JsObject rejectionEventPrototype)
    {
        public JsObject ErrorEventPrototype { get; } = errorEventPrototype;
        public JsObject RejectionEventPrototype { get; } = rejectionEventPrototype;
        public bool Reporting { get; set; }

        /// <summary>The "outstanding rejected promises weak set".</summary>
        public ConditionalWeakTable<JsPromise, object> Outstanding { get; } = [];
    }

    private static readonly ConditionalWeakTable<JsRealm, RealmState> States = [];
    private static readonly ConditionalWeakTable<JsRealm, Action<ErrorInfo>> UnhandledSinks = [];
    private static readonly object Present = new();

    public static void Install(JsRealm realm, JsObject eventPrototype)
    {
        var errorProto = new JsObject(eventPrototype);
        Getter<ErrorEventHost>(realm, errorProto, "ErrorEvent", "message", e => JsValue.String(e.Message));
        Getter<ErrorEventHost>(realm, errorProto, "ErrorEvent", "filename", e => JsValue.String(e.Filename));
        Getter<ErrorEventHost>(realm, errorProto, "ErrorEvent", "lineno", e => JsValue.Number(e.Lineno));
        Getter<ErrorEventHost>(realm, errorProto, "ErrorEvent", "colno", e => JsValue.Number(e.Colno));
        Getter<ErrorEventHost>(realm, errorProto, "ErrorEvent", "error", e => e.Error);
        EventTargetBinding.DefineSubtypeCtor(realm, errorProto, "ErrorEvent", (type, init) => new ErrorEventHost(type, EventTargetBinding.ReadInit(init))
        {
            Message = InitString(init, "message"),
            Filename = InitString(init, "filename"),
            Lineno = InitUint32(init, "lineno"),
            Colno = InitUint32(init, "colno"),
            Error = init.IsObject ? init.AsObject.Get("error") : JsValue.Undefined,
        });

        var rejectionProto = new JsObject(eventPrototype);
        Getter<PromiseRejectionEventHost>(realm, rejectionProto, "PromiseRejectionEvent", "promise", e => JsValue.Object(e.Promise));
        Getter<PromiseRejectionEventHost>(realm, rejectionProto, "PromiseRejectionEvent", "reason", e => e.Reason);
        EventTargetBinding.DefineSubtypeCtor(realm, rejectionProto, "PromiseRejectionEvent", (type, init) =>
        {
            var promise = init.IsObject ? init.AsObject.Get("promise") : JsValue.Undefined;
            if (!promise.IsObject)
            {
                throw new JsThrow(realm.NewTypeError("PromiseRejectionEvent: 'promise' is required and must be an object"));
            }

            return new PromiseRejectionEventHost(type, EventTargetBinding.ReadInit(init), promise.AsObject, init.AsObject.Get("reason"));
        });

        States.AddOrUpdate(realm, new RealmState(errorProto, rejectionProto));
        realm.NotifyRejectedPromises = batch => QueueGlobalTask(realm, () =>
        {
            foreach (var promise in batch)
            {
                FireUnhandledRejection(realm, promise);
            }
        });
        realm.NotifyRejectionHandled = promise =>
        {
            if (States.TryGetValue(realm, out var state) && state.Outstanding.Remove(promise))
            {
                QueueGlobalTask(realm, () => DispatchAtGlobal(realm, new PromiseRejectionEventHost(
                    "rejectionhandled", default, promise, promise.Result), state.RejectionEventPrototype));
            }
        };
    }

    /// <summary>Report an exception thrown by script: fire <c>error</c> at the
    /// global, then write <paramref name="consolePrefix"/> and the error to the
    /// console unless a handler canceled the event.</summary>
    public static void Report(JsRealm realm, JsValue error, JsThrow? thrown, string consolePrefix)
    {
        var ev = ErrorEventFor(error, thrown);
        if (!Fire(realm, ev))
        {
            Unhandled(realm, ev, $"{consolePrefix} {Describe(error)}");
        }
    }

    /// <summary>Whether <paramref name="exception"/> is the host stopping script, such as a
    /// navigation or script budget canceling the session. Callback entry points let it
    /// propagate to the host instead of reporting it as an uncaught page error.</summary>
    public static bool IsHostCancellation(Exception exception) => exception is OperationCanceledException;

    /// <summary>"Report an exception" for an exception that escaped a script callback. A
    /// script throw is reported through <see cref="Report"/>. Any other host failure goes to
    /// the console. Call it only for exceptions that are not host cancellation.</summary>
    public static void ReportCallbackException(JsRealm realm, Exception exception, string consolePrefix)
    {
        Debug.Assert(!IsHostCancellation(exception), "Host cancellation propagates to the host.");
        if (exception is JsThrow thrown)
        {
            Report(realm, thrown.Value, thrown, consolePrefix);
        }
        else
        {
            realm.ConsoleSink(ConsoleLevel.Error, $"{consolePrefix} {exception.Message}");
        }
    }

    /// <summary>Fire the <c>ErrorEvent</c> part of "report an exception".
    /// Returns true when a handler canceled it. An exception thrown while an
    /// error is being reported is not reported again.</summary>
    public static bool FireError(JsRealm realm, JsValue error, JsThrow? thrown) => Fire(realm, ErrorEventFor(error, thrown));

    /// <summary>"Report an exception" for a script with muted errors: the event
    /// carries no message, location or error from the script. Returns true when
    /// a handler canceled it.</summary>
    public static bool FireMutedError(JsRealm realm) => Fire(realm, ErrorEventFor(new ErrorInfo("Script error.", "", 0, 0), JsValue.Null));

    /// <summary>The <c>ErrorEvent</c> part of "report an exception" for a
    /// script whose parse failed: its error is a <c>SyntaxError</c> and its
    /// location is the parse error's. Returns true when a handler canceled it.</summary>
    /// <param name="realm">The realm of the script.</param>
    /// <param name="exception">The parse failure.</param>
    /// <param name="filename">The script's name, used when the exception names no module.</param>
    public static bool FireParseError(JsRealm realm, JsParseException exception, string filename) =>
        Fire(realm, ParseErrorEvent(realm, exception, filename));

    /// <summary>"Report an exception" for a script whose parse failed: fire
    /// <c>error</c> as <see cref="FireParseError"/> does, then write the message
    /// to the console unless a handler canceled the event.</summary>
    /// <param name="realm">The realm of the script.</param>
    /// <param name="exception">The parse failure.</param>
    /// <param name="filename">The script's name, used when the exception names no module.</param>
    public static void ReportParseError(JsRealm realm, JsParseException exception, string filename)
    {
        var ev = ParseErrorEvent(realm, exception, filename);
        if (!Fire(realm, ev))
        {
            Unhandled(realm, ev, ev.Message);
        }
    }

    private static ErrorEventHost ParseErrorEvent(JsRealm realm, JsParseException exception, string filename) =>
        ErrorEventFor(new ErrorInfo("Uncaught SyntaxError: " + exception.Message, exception.SourceUrl ?? filename,
            (uint)Math.Max(exception.Position.Line, 0), (uint)Math.Max(exception.Position.Column, 0)),
            realm.NewSyntaxError(exception.Reason));

    /// <summary>Report an error that the platform raises with no thrown value:
    /// fire <c>error</c> at the global with <paramref name="message"/>, then
    /// write it to the console unless a handler canceled the event.</summary>
    public static void ReportMessage(JsRealm realm, string message) =>
        ReportError(realm, new ErrorInfo(message, "", 0, 0));

    /// <summary>"Report an exception" with no error value: fire <c>error</c> at
    /// the global with <paramref name="info"/>, then write its message to the
    /// console unless a handler canceled the event.</summary>
    public static void ReportError(JsRealm realm, ErrorInfo info)
    {
        var ev = ErrorEventFor(info, JsValue.Null);
        if (!Fire(realm, ev))
        {
            Unhandled(realm, ev, info.Message);
        }
    }

    /// <summary>Give <paramref name="ev"/> the realm's <c>ErrorEvent</c> wrapper before a dispatch
    /// at a target other than the global.</summary>
    internal static void TrackErrorEvent(JsRealm realm, ErrorEventHost ev)
    {
        if (States.TryGetValue(realm, out var state))
        {
            EventTargetBinding.Track(realm, new JsEventWrapper(state.ErrorEventPrototype, ev));
        }
    }

    /// <summary>An error that reaches the global of <paramref name="realm"/>
    /// and that no handler cancels goes to <paramref name="sink"/> instead of
    /// the console. A dedicated worker uses it to tell its <c>Worker</c> object
    /// (HTML §8.1.4.6 "report an exception", step 7).</summary>
    public static void ForwardUnhandledErrors(JsRealm realm, Action<ErrorInfo> sink) => UnhandledSinks.AddOrUpdate(realm, sink);

    /// <summary>Fire a cancelable <c>ErrorEvent</c> whose <c>error</c> is null
    /// at <paramref name="target"/>. Returns true when a handler canceled it.</summary>
    public static bool DispatchError(JsRealm realm, EventTarget target, ErrorInfo info)
    {
        if (!States.TryGetValue(realm, out var state))
        {
            return false;
        }

        var ev = ErrorEventFor(info, JsValue.Null);
        ev.IsTrusted = true;
        EventTargetBinding.Track(realm, new JsEventWrapper(state.ErrorEventPrototype, ev));
        RunWithVm(realm, () => target.DispatchEvent(ev));
        return ev.DefaultPrevented;
    }

    private static ErrorEventHost ErrorEventFor(JsValue error, JsThrow? thrown)
    {
        var (file, line, column) = thrown?.Location ?? ("", 0, 0);
        return ErrorEventFor(new ErrorInfo("Uncaught " + StarlingScriptSession.DescribeThrow(error), file,
            (uint)Math.Max(line, 0), (uint)Math.Max(column, 0)), error);
    }

    private static ErrorEventHost ErrorEventFor(ErrorInfo info, JsValue error) =>
        new("error", new EventInit(Cancelable: true))
        {
            Message = info.Message,
            Filename = info.Filename,
            Lineno = info.Lineno,
            Colno = info.Colno,
            Error = error,
        };

    private static void Unhandled(JsRealm realm, ErrorEventHost ev, string consoleLine)
    {
        if (UnhandledSinks.TryGetValue(realm, out var sink))
        {
            sink(new ErrorInfo(ev.Message, ev.Filename, ev.Lineno, ev.Colno));
            return;
        }

        realm.ConsoleSink(ConsoleLevel.Error, consoleLine);
    }

    private static bool Fire(JsRealm realm, ErrorEventHost ev)
    {
        if (!States.TryGetValue(realm, out var state) || state.Reporting)
        {
            return false;
        }

        state.Reporting = true;
        try
        {
            return DispatchAtGlobal(realm, ev, state.ErrorEventPrototype);
        }
        finally
        {
            state.Reporting = false;
        }
    }

    /// <summary>The <c>onerror</c> handler of a global receives the event's
    /// fields as five arguments, and a <c>true</c> result cancels the event
    /// (HTML §8.1.8.1 "the event handler processing algorithm"). Returns false
    /// when the call is an ordinary handler call.</summary>
    public static bool TryInvokeGlobalOnError(JsRealm realm, JsObject target, string type, JsValue handler, Event ev)
    {
        if (type != "error" || ev is not ErrorEventHost e || !ReferenceEquals(target, realm.GlobalObject) || realm.ActiveVm is not { } vm)
        {
            return false;
        }

        try
        {
            var result = AbstractOperations.Call(vm, handler, JsValue.Object(target),
            [
                JsValue.String(e.Message), JsValue.String(e.Filename), JsValue.Number(e.Lineno), JsValue.Number(e.Colno), e.Error,
            ]);
            if (result.Kind == JsValueKind.Boolean && result.AsBool)
            {
                e.PreventDefault();
            }
        }
        catch (JsThrow jt)
        {
            Report(realm, jt.Value, jt, "Uncaught (in event listener)");
        }

        return true;
    }

    private static void FireUnhandledRejection(JsRealm realm, JsPromise promise)
    {
        if (promise.IsHandled || !States.TryGetValue(realm, out var state))
        {
            return;
        }

        var canceled = DispatchAtGlobal(realm, new PromiseRejectionEventHost(
            "unhandledrejection", new EventInit(Cancelable: true), promise, promise.Result), state.RejectionEventPrototype);
        if (!canceled)
        {
            realm.ConsoleSink(ConsoleLevel.Error, $"Uncaught (in promise) {JsRuntime.DescribeRejectionReason(promise.Result)}");
        }

        if (!promise.IsHandled)
        {
            state.Outstanding.AddOrUpdate(promise, Present);
        }
    }

    /// <summary>Dispatch a host-created event at the global object with its
    /// interface's wrapper. Returns true when a handler canceled it.</summary>
    internal static bool DispatchAtGlobal(JsRealm realm, Event ev, JsObject prototype)
    {
        if (EventTargetBinding.ResolveHost(JsValue.Object(realm.GlobalObject)) is not { } host)
        {
            return false;
        }

        EventTargetBinding.Track(realm, new JsEventWrapper(prototype, ev));
        RunWithVm(realm, () => host.DispatchEvent(ev));
        return ev.DefaultPrevented;
    }

    internal static void RunWithVm(JsRealm realm, Action body)
    {
        if (realm.ActiveVm is null && WindowBinding.RuntimeForRealm(realm) is { } runtime)
        {
            runtime.WithActiveVm(body);
        }
        else
        {
            body();
        }
    }

    /// <summary>Queue a task on the session's loop, or run it now when the
    /// realm has no loop.</summary>
    private static void QueueGlobalTask(JsRealm realm, Action task)
    {
        if (!MessagingBinding.TryQueueTask(realm, task))
        {
            task();
        }
    }

    private static string Describe(JsValue error) =>
        StarlingScriptSession.ExtractJsStack(error) ?? StarlingScriptSession.DescribeThrow(error);

    internal static void Getter<T>(JsRealm realm, JsObject proto, string interfaceName, string name, Func<T, JsValue> read)
        where T : Event =>
        EventTargetBinding.DefineAccessor(realm, proto, name, (thisV, _) =>
            EventTargetBinding.TryGetHostEvent(thisV, out var e) && e is T typed
                ? read(typed)
                : throw new JsThrow(realm.NewTypeError($"'get {name}' called on an object that is not a valid instance of {interfaceName}.")));

    internal static string InitString(JsValue init, string key) =>
        init.IsObject && init.AsObject.Get(key) is { IsUndefined: false } value ? JsValue.ToStringValue(value) : "";

    private static uint InitUint32(JsValue init, string key)
    {
        if (!init.IsObject || init.AsObject.Get(key) is not { IsUndefined: false } value)
        {
            return 0;
        }

        var n = JsValue.ToNumber(value);
        return double.IsFinite(n) ? unchecked((uint)(long)(Math.Truncate(n) % 4294967296.0 + 4294967296.0)) : 0;
    }
}
