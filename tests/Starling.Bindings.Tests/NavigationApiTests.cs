// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class NavigationApiTests
{
    private const string Html = "https://html.spec.whatwg.org/multipage/nav-history-apis.html";

    [SpecFact]
    [Spec("html", Html + "#navigation-interface", "7.2.6.1")]
    public void Interfaces_exist_and_only_the_events_construct()
    {
        using var page = new SessionPage();

        page.Run("""
            function attempt(f) { try { f(); return 'ok'; } catch (e) { return e.name; } }
            log(navigation instanceof Navigation);
            log(navigation instanceof EventTarget);
            log(navigation === window.navigation);
            log(attempt(() => new Navigation()));
            log(attempt(() => new NavigationHistoryEntry()));
            log(attempt(() => new NavigationTransition()));
            log(attempt(() => new NavigationActivation()));
            log(attempt(() => new NavigationDestination()));
            log(attempt(() => new NavigationPrecommitController()));
            log(attempt(() => new NavigateEvent('navigate')));
            log(attempt(() => new NavigationCurrentEntryChangeEvent('currententrychange', {})));
            """);

        page.Log.Should().Equal("true", "true", "true", "TypeError", "TypeError", "TypeError", "TypeError", "TypeError",
            "TypeError", "TypeError", "TypeError");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigation-entries", "7.2.6.3")]
    public void Entries_follow_pushState_and_replaceState()
    {
        using var page = new SessionPage();

        page.Run("""
            var first = navigation.currentEntry;
            log([first.url, first.index, first.sameDocument, navigation.entries().length].join(' '));
            history.pushState(null, '', 'second');
            var second = navigation.currentEntry;
            log([second.url, second.index, second.key !== first.key, second.id !== first.id].join(' '));
            history.replaceState(null, '', 'third');
            var third = navigation.currentEntry;
            log([third.url, third.index, third.key === second.key, third.id !== second.id].join(' '));
            log(navigation.entries().map(e => e.url.split('/').pop()).join(','));
            log([navigation.entries()[0] === first, navigation.canGoBack, navigation.canGoForward].join(' '));
            """);

        page.Log.Should().Equal(
            SessionPage.Url + " 0 true 1",
            "https://example.test/app/second 1 true true",
            "https://example.test/app/third 1 true true",
            "index.html,third",
            "true true false");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigation-updatecurrententry", "7.2.6.3")]
    public void UpdateCurrentEntry_stores_a_clone_and_fires_currententrychange()
    {
        using var page = new SessionPage();

        page.Run("""
            var state = { count: 1 };
            navigation.addEventListener('currententrychange', e =>
                log([e.constructor.name, String(e.navigationType), e.from === navigation.currentEntry, e.isTrusted].join(' ')));
            log(navigation.currentEntry.getState() === undefined);
            navigation.updateCurrentEntry({ state });
            state.count = 2;
            var read = navigation.currentEntry.getState();
            log([read.count, read !== navigation.currentEntry.getState()].join(' '));
            try { navigation.updateCurrentEntry({ state: () => 1 }); } catch (e) { log(e.name); }
            try { navigation.updateCurrentEntry({}); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("true", "NavigationCurrentEntryChangeEvent null true true", "1 true", "DataCloneError", "TypeError");
    }

    [SpecFact]
    [Spec("html", Html + "#fire-a-push/replace/reload-navigate-event", "7.2.6.10")]
    public void PushState_fires_a_navigate_event_before_the_entry_changes()
    {
        using var page = new SessionPage();

        page.Run("""
            navigation.onnavigate = e => {
                log([e.navigationType, e.destination.url, e.destination.sameDocument, e.cancelable, e.canIntercept,
                    e.hashChange, e.userInitiated, String(e.formData), e.signal.aborted, location.pathname].join(' '));
            };
            history.pushState({ a: 1 }, '', 'next');
            log(location.pathname);
            """);

        page.Log.Should().Equal("push https://example.test/app/next true true true false false null false /app/index.html", "/app/next");
    }

    [SpecFact]
    [Spec("html", Html + "#fire-a-push/replace/reload-navigate-event", "7.2.6.10")]
    public void Canceling_the_navigate_event_stops_pushState_and_fragment_navigation()
    {
        using var page = new SessionPage();

        page.Run("""
            navigation.addEventListener('navigate', e => e.preventDefault());
            addEventListener('hashchange', () => log('hashchange'));
            history.pushState(null, '', 'next');
            location.hash = 'frag';
            log([location.href, history.length, navigation.entries().length].join(' '));
            """);

        page.Log.Should().Equal(SessionPage.Url + " 1 1");
    }

    [SpecFact]
    [Spec("html", Html + "#navigate-event-firing", "7.2.6.10")]
    public void Fragment_navigation_fires_events_in_spec_order()
    {
        using var page = new SessionPage();

        page.Run("""
            navigation.onnavigate = e => log('navigate ' + e.navigationType + ' ' + e.hashChange);
            navigation.oncurrententrychange = e => log('currententrychange ' + e.navigationType);
            navigation.onnavigatesuccess = () => log('navigatesuccess');
            addEventListener('popstate', e => log('popstate ' + e.state));
            addEventListener('hashchange', () => log('hashchange'));
            location.hash = 'one';
            log('sync');
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("navigate push true", "currententrychange push", "popstate null", "sync", "navigatesuccess", "hashchange");
    }

    [SpecFact]
    [Spec("html", Html + "#potentially-reset-the-focus", "7.2.6.10")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#autofocus-delegate", "6.6.3")]
    public void A_finished_interception_focuses_the_first_focusable_autofocus_element()
    {
        using var page = new SessionPage();

        page.Run("""
            var skipped = document.body.appendChild(document.createElement('button'));
            skipped.disabled = true;
            skipped.autofocus = true;
            var field = document.body.appendChild(document.createElement('input'));
            field.autofocus = true;
            field.addEventListener('focus', () => log('focus input'));
            navigation.onnavigate = e => e.intercept();
            navigation.navigate('#next').finished.then(() => log('active ' + document.activeElement.localName));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("focus input", "active input");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigateevent-intercept", "7.2.6.9")]
    public void Intercept_commits_a_cross_document_navigation_in_the_same_document()
    {
        using var page = new SessionPage();

        page.Run("""
            var release;
            navigation.onnavigate = e => {
                log('navigate ' + e.destination.sameDocument);
                e.intercept({ handler: () => new Promise(r => release = r) });
            };
            navigation.oncurrententrychange = () => log('currententrychange ' + location.pathname);
            navigation.onnavigatesuccess = () => log('navigatesuccess ' + (navigation.transition !== null));
            var result = navigation.navigate('/elsewhere', { state: { n: 7 }, info: 'why' });
            log('transition ' + navigation.transition.navigationType + ' ' + navigation.transition.from.url.split('/').pop());
            result.committed.then(entry => log('committed ' + entry.url.split('/').pop() + ' ' + entry.getState().n));
            result.finished.then(entry => log('finished ' + (entry === navigation.currentEntry)));
            navigation.transition.finished.then(() => log('transition finished'));
            """);
        page.PumpUntilIdle();
        page.Run("release();");
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "navigate false",
            "currententrychange /elsewhere",
            "transition push index.html",
            "committed elsewhere 7",
            "navigatesuccess true",
            "finished true",
            "transition finished");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("html", Html + "#abort-the-ongoing-navigation", "7.2.6.10")]
    public void A_newer_navigation_aborts_the_intercepted_one()
    {
        using var page = new SessionPage();

        page.Run("""
            var signals = [];
            navigation.onnavigate = e => {
                signals.push(e.signal);
                e.signal.onabort = () => log('abort ' + e.signal.reason.name);
                e.intercept({ handler: () => new Promise(() => {}) });
            };
            navigation.onnavigateerror = e => log('navigateerror ' + e.constructor.name + ' ' + e.error.name + ' ' + e.message);
            var first = navigation.navigate('#a');
            var firstTransition = navigation.transition;
            first.finished.catch(e => log('finished ' + e.name));
            firstTransition.finished.catch(e => log('transition ' + e.name));
            navigation.navigate('#b');
            log([signals[0].aborted, signals[1].aborted, navigation.transition !== firstTransition].join(' '));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "abort AbortError",
            "navigateerror ErrorEvent AbortError The navigation was aborted.",
            "true false true",
            "finished AbortError",
            "transition AbortError");
    }

    [SpecFact]
    [Spec("html", Html + "#process-navigate-event-handler-failure", "7.2.6.10")]
    public void A_rejected_handler_fires_navigateerror_and_rejects_finished()
    {
        using var page = new SessionPage();

        page.Run("""
            navigation.onnavigate = e => e.intercept({ handler: () => Promise.reject(new RangeError('bad')) });
            navigation.onnavigateerror = e => log('navigateerror ' + e.error.message);
            var result = navigation.navigate('#x');
            result.committed.then(() => log('committed'));
            result.finished.catch(e => log('finished ' + e.name));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("navigateerror bad", "committed", "finished RangeError");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigation-navigate", "7.2.6.4")]
    public void Navigate_rejects_bad_requests_with_the_spec_errors()
    {
        using var page = new SessionPage();

        page.Run("""
            function outcome(label, result) {
                result.committed.catch(e => log(label + ' committed ' + e.name));
                result.finished.catch(e => log(label + ' finished ' + e.name));
            }
            outcome('syntax', navigation.navigate('https://exa mple.test:99999/'));
            outcome('javascript', navigation.navigate('javascript:void 0'));
            outcome('clone', navigation.navigate('#a', { state: Symbol() }));
            outcome('traverse', navigation.traverseTo('missing'));
            outcome('back', navigation.back());
            outcome('forward', navigation.forward());
            try { navigation.navigate('#a', { history: 'sideways' }); } catch (e) { log('history ' + e.name); }
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "history TypeError",
            "syntax committed SyntaxError", "syntax finished SyntaxError",
            "javascript committed NotSupportedError", "javascript finished NotSupportedError",
            "clone committed DataCloneError", "clone finished DataCloneError",
            "traverse committed InvalidStateError", "traverse finished InvalidStateError",
            "back committed InvalidStateError", "back finished InvalidStateError",
            "forward committed InvalidStateError", "forward finished InvalidStateError");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigateevent-intercept", "7.2.6.9")]
    public void Intercept_checks_trust_dispatch_and_cancelation()
    {
        using var page = new SessionPage();

        page.Run("""
            var saved;
            navigation.onnavigate = e => {
                saved = e;
                e.preventDefault();
                try { e.intercept(); } catch (x) { log('canceled ' + x.name); }
            };
            history.pushState(null, '', 'a');
            try { saved.intercept(); } catch (x) { log('after ' + x.name); }
            var synthetic = new NavigateEvent('navigate', { destination: saved.destination, signal: new AbortController().signal });
            try { synthetic.intercept(); } catch (x) { log('untrusted ' + x.name); }
            try { saved.scroll(); } catch (x) { log('scroll ' + x.name); }
            """);

        page.Log.Should().Equal("canceled InvalidStateError", "after InvalidStateError", "untrusted SecurityError", "scroll InvalidStateError");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigation-traverseto", "7.2.6.4")]
    public void Back_and_forward_traverse_same_document_entries_in_a_task()
    {
        using var page = new SessionPage();

        page.Run("""
            history.pushState('two', '', 'two');
            history.pushState('three', '', 'three');
            navigation.onnavigate = e => log('navigate ' + e.navigationType + ' ' + e.destination.index + ' ' + e.destination.url.split('/').pop());
            addEventListener('popstate', e => log('popstate ' + e.state));
            var result = navigation.back();
            log('sync ' + location.pathname);
            result.committed.then(entry => log('committed ' + entry.index));
            result.finished.then(entry => log('finished ' + entry.index));
            """);
        page.PumpUntilIdle();
        page.Run("""
            var key = navigation.entries()[0].key;
            navigation.traverseTo(key).finished.then(entry => log('traverseTo ' + entry.index + ' ' + location.pathname));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "sync /app/three",
            "navigate traverse 1 two",
            "popstate two",
            "committed 1",
            "finished 1",
            "navigate traverse 0 index.html",
            "popstate null",
            "traverseTo 0 /app/index.html");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigationhistoryentry-ondispose", "7.2.6.2")]
    public void Pruned_forward_entries_fire_dispose()
    {
        using var page = new SessionPage();

        page.Run("""
            history.pushState(null, '', 'two');
            var two = navigation.currentEntry;
            two.ondispose = e => log('dispose ' + e.isTrusted);
            history.back();
            history.pushState(null, '', 'other');
            log([two.index, navigation.entries().length].join(' '));
            """);

        page.Log.Should().Equal("dispose true", "-1 2");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigation-reload", "7.2.6.4")]
    public void An_intercepted_reload_keeps_the_entry_and_replaces_its_state()
    {
        using var page = new SessionPage();

        page.Run("""
            var before = navigation.currentEntry;
            navigation.onnavigate = e => {
                log(e.navigationType + ' ' + e.destination.getState().v);
                e.intercept();
            };
            navigation.reload({ state: { v: 3 } }).finished.then(entry =>
                log([entry === before, entry.getState().v, navigation.entries().length].join(' ')));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("reload 3", "true 3 1");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigation-navigate", "7.2.6.4")]
    public void A_navigate_listener_that_navigates_again_stops_at_the_stack_limit()
    {
        using var page = new SessionPage();

        page.Run("""
            var depth = 0;
            navigation.onnavigate = () => { depth++; navigation.navigate('#d' + depth); };
            navigation.navigate('#start');
            log(depth > 1);
            navigation.onnavigate = null;
            var before = navigation.entries().length;
            history.pushState(null, '', 'after');
            log([location.pathname, navigation.entries().length - before].join(' '));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("true", "/app/after 1");
        page.Errors.Should().Contain(error => error.StartsWith("Uncaught (in event listener)", StringComparison.Ordinal));
    }

    [SpecFact]
    [Spec("html", Html + "#inform-the-navigation-api-about-aborting-navigation", "7.2.6.10")]
    public void A_navigateerror_listener_that_always_navigates_cannot_hold_the_abort_loop()
    {
        using var page = new SessionPage();

        page.Run("""
            var errors = 0;
            navigation.onnavigate = e => e.intercept({ handler: () => new Promise(() => {}) });
            navigation.onnavigateerror = () => { errors++; location.hash = 'n' + errors; };
            navigation.navigate('#a');
            navigation.navigate('#b');
            log([errors, location.hash].join(' '));
            """);

        page.Log.Should().Equal("32 #b");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigationprecommitcontroller-redirect", "7.2.6.9")]
    public void A_precommit_handler_delays_the_commit_and_can_redirect()
    {
        using var page = new SessionPage();

        page.Run("""
            var release;
            navigation.onnavigate = e => e.intercept({
                precommitHandler: controller => {
                    controller.redirect('/redirected', { state: 'moved', info: 'later' });
                    controller.addHandler(() => log('added handler ' + location.pathname + ' ' + e.info));
                    return new Promise(r => release = r);
                },
            });
            navigation.oncurrententrychange = () => log('currententrychange ' + location.pathname);
            var result = navigation.navigate('/requested');
            result.committed.then(entry => log('committed ' + entry.url.split('/').pop() + ' ' + entry.getState()));
            log('before release ' + location.pathname);
            """);
        page.PumpUntilIdle();
        page.Run("release();");
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "before release /app/index.html",
            "currententrychange /redirected",
            "added handler /redirected later",
            "committed redirected moved");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigateevent-intercept", "7.2.6.9")]
    public void A_traverse_event_from_the_browser_cannot_take_a_precommit_handler_or_be_canceled()
    {
        using var page = new SessionPage();

        page.Run("""
            history.pushState(null, '', 'two');
            navigation.onnavigate = e => {
                log([e.navigationType, e.cancelable, e.userInitiated].join(' '));
                try { e.intercept({ precommitHandler: () => {} }); } catch (x) { log(x.name); }
                e.preventDefault();
            };
            """);
        var handled = page.Session.TryTraverseHistory(-1);
        page.Run("log(location.pathname);");

        handled.Should().BeTrue();
        page.Log.Should().Equal("traverse false true", "InvalidStateError", "/app/index.html");
    }

    [SpecFact]
    [Spec("html", Html + "#fire-a-push/replace/reload-navigate-event", "7.2.6.10")]
    public void A_clicked_link_to_another_document_fires_navigate_and_can_be_intercepted()
    {
        using var page = new SessionPage();

        page.Run("""
            var a = document.createElement('a');
            a.href = '/page2';
            document.body.appendChild(a);
            navigation.onnavigate = e => {
                log([e.navigationType, e.destination.url, e.sourceElement === a, e.userInitiated, e.canIntercept].join(' '));
                e.intercept();
            };
            a.click();
            log(location.pathname);
            """);

        page.Log.Should().Equal("push https://example.test/page2 true false true", "/page2");
    }

    [SpecFact]
    [Spec("html", Html + "#fire-a-push/replace/reload-navigate-event", "7.2.6.10")]
    public void A_POST_form_submission_exposes_its_entries_as_formData()
    {
        using var page = new SessionPage();

        page.Run("""
            document.body.innerHTML = '<form method=post action="/submit"><input name=q value="a b"><button>go</button></form>';
            navigation.onnavigate = e => {
                log([e.navigationType, e.destination.url, e.formData.get('q'), e.sourceElement.localName].join(' '));
                e.intercept();
            };
            document.querySelector('button').click();
            log(location.pathname);
            """);

        page.Log.Should().Equal("push https://example.test/submit a b button", "/submit");
    }

    [SpecFact]
    [Spec("html", Html + "#fire-a-push/replace/reload-navigate-event", "7.2.6.10")]
    public void A_GET_form_submission_navigates_to_the_encoded_query()
    {
        using var page = new SessionPage();

        page.Run("""
            document.body.innerHTML = '<form action="/search"><input name=q value="x&y z"></form>';
            navigation.onnavigate = e => {
                log([e.destination.url, String(e.formData)].join(' '));
                e.preventDefault();
            };
            document.querySelector('form').requestSubmit();
            log(location.pathname);
            """);

        page.Log.Should().Equal("https://example.test/search?q=x%26y+z null", "/app/index.html");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-history-go", "7.2.5")]
    public void History_go_zero_fires_a_reload_navigate_event()
    {
        using var page = new SessionPage();

        page.Run("""
            navigation.onnavigate = e => {
                log([e.navigationType, e.cancelable, e.destination.sameDocument].join(' '));
                e.intercept();
            };
            navigation.onnavigatesuccess = () => log('navigatesuccess');
            history.go(0);
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("reload true false", "navigatesuccess");
    }

    [SpecFact]
    [Spec("html", Html + "#dom-navigation-activation", "7.2.6.5")]
    public void Activation_describes_the_initial_load()
    {
        using var page = new SessionPage();

        page.Run("""
            var a = navigation.activation;
            log([a instanceof NavigationActivation, a.navigationType, a.from, a.entry === navigation.currentEntry].join(' '));
            """);

        page.Log.Should().Equal("true push  true");
    }
}
