// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Uncaught exceptions and unhandled promise rejections reach the global
/// object as events before the console sees them.
/// </summary>
[TestClass]
public sealed class ErrorReportingTests
{
    private const string ReportUrl = "https://html.spec.whatwg.org/multipage/webappapis.html#report-an-exception";
    private const string ReportSection = "8.1.4.6 Runtime script errors";
    private const string RejectionUrl = "https://html.spec.whatwg.org/multipage/webappapis.html#unhandled-promise-rejections";
    private const string RejectionSection = "8.1.4.7 Unhandled promise rejections";

    [SpecFact]
    [Spec("html", ReportUrl, ReportSection)]
    public void Timer_exception_fires_an_ErrorEvent_and_calls_onerror_with_five_arguments()
    {
        using var page = new SessionPage();
        page.Run("""
            var thrown;
            addEventListener('error', function (e) {
                log([e instanceof ErrorEvent, e.type, e.message, e.filename, e.lineno, e.colno > 0,
                     e.error === thrown, e.cancelable, e.bubbles, e.target === window].join('|'));
            });
            window.onerror = function (message, source, line, column, error) {
                log(['onerror', arguments.length, message, source, line, error === thrown, this === window].join('|'));
            };
            setTimeout(function () {
                throw (thrown = new TypeError('boom'));
            }, 0);
            """);

        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "true|error|Uncaught TypeError: boom|https://example.test/app/test.js|10|true|true|true|false|true",
            "onerror|5|Uncaught TypeError: boom|https://example.test/app/test.js|10|true|true");
        page.Errors.Should().ContainSingle().Which.Should().StartWith("Uncaught (in timer) TypeError: boom");
    }

    [SpecFact]
    [Spec("html", ReportUrl, ReportSection)]
    public void A_canceled_error_event_suppresses_the_console_line()
    {
        using var page = new SessionPage();
        page.Run("""
            var calls = 0;
            window.onerror = function () { calls++; return calls === 1; };
            addEventListener('error', function (e) { if (calls === 2) { e.preventDefault(); } });
            setTimeout(function () { throw new Error('first'); }, 0);
            requestAnimationFrame(function () { throw new Error('second'); });
            setTimeout(function () { throw new Error('third'); }, 100);
            """);

        page.PumpUntilIdle();

        page.Errors.Should().ContainSingle().Which.Should().Contain("Error: third");
    }

    [SpecFact]
    [Spec("html", ReportUrl, ReportSection)]
    public void An_exception_in_an_error_handler_is_logged_without_recursion()
    {
        using var page = new SessionPage();
        page.Run("""
            var calls = 0;
            addEventListener('error', function () { calls++; log('handler ' + calls); throw new Error('inner'); });
            setTimeout(function () { throw new Error('outer'); }, 0);
            """);

        page.PumpUntilIdle();

        page.Log.Should().Equal("handler 1");
        page.Errors.Should().HaveCount(2);
        page.Errors.Should().Contain(line => line.Contains("Error: inner", StringComparison.Ordinal));
        page.Errors.Should().Contain(line => line.Contains("Error: outer", StringComparison.Ordinal));
    }

    [SpecFact]
    [Spec("html", ReportUrl, ReportSection)]
    public void Listener_microtask_and_classic_script_exceptions_are_reported_at_the_global()
    {
        using var page = new SessionPage();
        page.Run("""
            addEventListener('error', function (e) { log(e.error.message); e.preventDefault(); });
            document.body.addEventListener('click', function () { throw new Error('listener'); });
            document.body.click();
            queueMicrotask(function () { throw new Error('microtask'); });
            """);
        page.Run("throw new Error('script');");
        page.PumpUntilIdle();

        page.Log.Should().Equal("listener", "microtask", "script");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", ReportUrl, ReportSection)]
    public void An_uncanceled_classic_script_exception_still_reaches_the_host()
    {
        using var page = new SessionPage();
        page.Run("addEventListener('error', function (e) { log(e.message); });");

        var act = () => page.Run("null.x;");

        act.Should().Throw<ScriptThrow>();
        page.Log.Should().ContainSingle().Which.Should().StartWith("Uncaught TypeError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#dom-reporterror", ReportSection)]
    public void ReportError_fires_a_cancelable_ErrorEvent()
    {
        using var page = new SessionPage();
        page.Run("""
            addEventListener('error', function (e) { log(e.error); if (e.error === 'quiet') { e.preventDefault(); } });
            reportError('quiet');
            reportError('loud');
            """);

        page.Log.Should().Equal("quiet", "loud");
        page.Errors.Should().Equal("Uncaught loud");
    }

    [SpecFact]
    [Spec("html", RejectionUrl, RejectionSection)]
    public void Unhandled_rejection_fires_a_PromiseRejectionEvent_after_the_microtask_checkpoint()
    {
        using var page = new SessionPage();
        page.Run("""
            var p;
            addEventListener('unhandledrejection', function (e) {
                log([e instanceof PromiseRejectionEvent, e.promise === p, e.reason.message, e.cancelable].join('|'));
            });
            window.onunhandledrejection = function (e) { log('handler ' + (e.promise === p)); };
            p = Promise.reject(new Error('nope'));
            Promise.reject(1).catch(function () {});
            log('sync');
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("sync", "true|true|nope|true", "handler true");
        page.Errors.Should().ContainSingle().Which.Should().Contain("Uncaught (in promise)");
    }

    [SpecFact]
    [Spec("html", RejectionUrl, RejectionSection)]
    public void Canceling_unhandledrejection_suppresses_the_console_line_and_a_late_handler_fires_rejectionhandled()
    {
        using var page = new SessionPage();
        page.Run("""
            var p = Promise.reject(new Error('late'));
            addEventListener('unhandledrejection', function (e) { log('unhandled'); e.preventDefault(); });
            addEventListener('rejectionhandled', function (e) {
                log(['handled', e instanceof PromiseRejectionEvent, e.promise === p, e.reason.message, e.cancelable].join('|'));
            });
            setTimeout(function () { p.catch(function () {}); log('caught'); }, 10);
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("unhandled", "caught", "handled|true|true|late|false");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#errorevent", ReportSection)]
    public void ErrorEvent_constructor_reads_its_init_dictionary()
    {
        using var page = new SessionPage();
        page.Run("""
            var error = {};
            var full = new ErrorEvent('error', { message: 'm', filename: 'f.js', lineno: 3, colno: 4.9, error: error, cancelable: true });
            var empty = new ErrorEvent('x');
            log([full.message, full.filename, full.lineno, full.colno, full.error === error, full.cancelable].join('|'));
            log([empty.message === '', empty.filename === '', empty.lineno, empty.colno, empty.error === undefined].join('|'));
            log(Object.getPrototypeOf(ErrorEvent.prototype) === Event.prototype);
            var getter = Object.getOwnPropertyDescriptor(ErrorEvent.prototype, 'message').get;
            try { getter.call(new Event('x')); log('no throw'); } catch (e) { log(e.constructor.name); }
            """);

        page.Log.Should().Equal("m|f.js|3|4|true|true", "true|true|0|0|true", "true", "TypeError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#promiserejectionevent", RejectionSection)]
    public void PromiseRejectionEvent_constructor_requires_a_promise()
    {
        using var page = new SessionPage();
        page.Run("""
            var p = Promise.resolve(1);
            var e = new PromiseRejectionEvent('unhandledrejection', { promise: p, reason: 'r' });
            log([e.promise === p, e.reason, e.type].join('|'));
            try { new PromiseRejectionEvent('x', {}); log('no throw'); } catch (err) { log(err.constructor.name); }
            try { new PromiseRejectionEvent('x'); log('no throw'); } catch (err) { log(err.constructor.name); }
            """);

        page.Log.Should().Equal("true|r|unhandledrejection", "TypeError", "TypeError");
    }
}
