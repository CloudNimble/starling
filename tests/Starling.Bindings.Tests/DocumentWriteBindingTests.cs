// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Html;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §8.4 dynamic markup insertion on a loaded document:
/// <c>document.open()</c>, <c>write()</c>, <c>writeln()</c> and
/// <c>close()</c> replace the document through a script-created parser.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#dynamic-markup-insertion", "8.4")]
public sealed class DocumentWriteBindingTests
{
    private const string OpenUrl = "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#document-open-steps";
    private const string WriteUrl = "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#document-write-steps";
    private const string CloseUrl = "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#dom-document-close";

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void Write_after_load_opens_the_document_and_parses_the_markup_into_it()
    {
        using var page = new SessionPage();
        page.Run("""
            document.body.innerHTML = '<p id=old>old</p>';
            document.write('<!doctype html><title>T</title><p id=new>new</p>');
            """);

        page.Errors.Should().BeEmpty();
        page.Document.ReadyState.Should().Be(DocumentReadyState.Loading);
        HtmlSerializer.SerializeChildren(page.Document).Should().Be(
            "<!DOCTYPE html><html><head><title>T</title></head><body><p id=\"new\">new</p></body></html>");
    }

    [SpecFact]
    [Spec("html", CloseUrl, "8.4.2")]
    public void Close_ends_the_parse_then_fires_DOMContentLoaded_and_load_as_tasks()
    {
        using var page = new SessionPage();
        page.Run("""
            document.open();
            document.write('<p>x');
            var events = [];
            document.addEventListener('DOMContentLoaded', function () { events.push('DOMContentLoaded:' + document.readyState); });
            window.addEventListener('load', function () { events.push('load:' + document.readyState); });
            document.close();
            events.push('closed:' + document.readyState);
            """);
        page.PumpUntilIdle();
        page.Run("log(events.join())");

        Log(page).Should().Equal("closed:interactive,DOMContentLoaded:interactive,load:complete");
        page.Document.Body!.InnerHTML.Should().Be("<p>x</p>");
    }

    [SpecFact]
    [Spec("html", OpenUrl, "8.4.1")]
    public void Open_erases_listeners_and_handlers_and_returns_the_document()
    {
        using var page = new SessionPage();
        page.Run("""
            var fired = [];
            document.addEventListener('ping', function () { fired.push('document listener'); });
            document.body.addEventListener('ping', function () { fired.push('body listener'); });
            window.addEventListener('ping', function () { fired.push('window listener'); });
            window.onmessage = function () {};
            var same = document.open() === document;
            document.dispatchEvent(new Event('ping'));
            window.dispatchEvent(new Event('ping'));
            document.write('<body>');
            log(same);
            log(fired.length);
            log(window.onmessage);
            """);

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("true", "0", "null");
    }

    [SpecFact]
    [Spec("html", OpenUrl, "8.4.1")]
    public void Open_replaces_the_history_entry_with_the_same_URL_and_state()
    {
        using var page = new SessionPage();
        page.Run("""
            history.replaceState({ a: 1 }, '', '#frag');
            var before = navigation.currentEntry;
            var length = history.length;
            var changes = [];
            var navigates = 0;
            navigation.addEventListener('currententrychange', function (e) { changes.push(e.navigationType + ' ' + (e.from === before)); });
            navigation.addEventListener('navigate', function () { navigates++; });
            document.open();
            document.write('<body>');
            log(changes.join());
            log(navigates);
            log(navigation.currentEntry !== before);
            log(navigation.currentEntry.key === before.key);
            log(location.hash + ' ' + history.state.a + ' ' + (history.length === length));
            """);

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("replace true", "0", "true", "true", "#frag 1 true");
    }

    [SpecFact]
    [Spec("html", OpenUrl, "8.4.1")]
    public void Open_destroys_the_frames_it_removes_and_moveBefore_keeps_them()
    {
        using var page = new SessionPage();
        page.Run("""
            var moved = document.createElement('iframe');
            var removed = document.createElement('iframe');
            var holder = document.createElement('div');
            document.body.append(moved, removed, holder);
            var movedWindow = moved.contentWindow, removedWindow = removed.contentWindow;
            var results = [];
            function probe(name, win) {
                return LockManager.prototype.request.call(win.navigator.locks, 'L', function () {})
                    .then(function () { results.push(name + ' alive'); }, function (e) { results.push(name + ' ' + e.name); });
            }
            holder.moveBefore(moved, null);
            probe('moved', movedWindow);
            """);
        page.PumpUntilIdle();
        page.Run("""
            document.open();
            document.write('<body>');
            probe('removed', removedWindow).then(function () { log(results.join()); });
            """);
        page.PumpUntilIdle();

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("moved alive,removed InvalidStateError");
    }

    [SpecFact]
    [Spec("html", OpenUrl, "8.4.1")]
    public void Open_sets_no_quirks_mode_until_the_written_doctype_decides()
    {
        using var page = new SessionPage();
        page.Run("""
            document.open();
            var opened = document.compatMode;
            document.write('<html><body>');
            log(opened);
            log(document.compatMode);
            """);

        Log(page).Should().Equal("CSS1Compat", "BackCompat");
    }

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void Write_joins_its_arguments_and_writeln_adds_a_line_feed()
    {
        using var page = new SessionPage();
        page.Run("""
            document.open();
            document.write('<pre id=p>', 'a', 1, null);
            document.writeln('b');
            document.write('c</pre>');
            document.close();
            log(JSON.stringify(document.getElementById('p').textContent));
            log(document.write.length + ',' + document.writeln.length + ',' + document.open.length + ',' + document.close.length);
            """);

        Log(page).Should().Equal("\"a1nullb\\nc\"", "0,0,0,0");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#scriptEndTag", "13.2.6.4.8")]
    public void Write_from_a_written_script_inserts_before_the_rest_of_the_outer_write()
    {
        using var page = new SessionPage();
        page.Run("""
            document.open();
            document.write('<p>1</p><script>document.write("<p>2</p>")<\/script><p>3</p>');
            document.close();
            """);

        page.Document.Body!.InnerHTML.Should().Be("<p>1</p><script>document.write(\"<p>2</p>\")</script><p>2</p><p>3</p>");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#throw-on-dynamic-markup-insertion-counter", "8.4")]
    public void A_custom_element_constructor_run_by_the_parser_cannot_write()
    {
        using var page = new SessionPage();
        page.Run("""
            var results = [];
            customElements.define('x-writer', class extends HTMLElement {
              constructor() {
                super();
                for (const name of ['write', 'open', 'close']) {
                  try { document[name](''); results.push(name + ':none'); } catch (e) { results.push(name + ':' + e.name); }
                }
              }
            });
            document.open();
            document.write('<x-writer></x-writer>');
            document.close();
            log(results.join());
            """);

        Log(page).Should().Equal("write:InvalidStateError,open:InvalidStateError,close:InvalidStateError");
    }

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void Dynamic_markup_insertion_throws_in_an_xml_document()
    {
        using var page = new SessionPage();
        page.Run("""
            var xml = document.implementation.createDocument(null, 'root');
            var results = [];
            for (const name of ['write', 'writeln', 'open', 'close']) {
              try { xml[name](); results.push(name + ':none'); } catch (e) { results.push(name + ':' + e.name); }
            }
            log(results.join());
            """);

        Log(page).Should().Equal("write:InvalidStateError,writeln:InvalidStateError,open:InvalidStateError,close:InvalidStateError");
    }

    [SpecFact]
    [Spec("html", CloseUrl, "8.4.2")]
    public void Close_without_a_script_created_parser_does_nothing()
    {
        using var page = new SessionPage();
        page.Run("document.close(); log(document.readyState); log(document.body !== null);");

        Log(page).Should().Equal("complete", "true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#dom-document-open-window", "8.4.1")]
    public void Open_with_three_arguments_opens_no_window_and_keeps_the_document()
    {
        using var page = new SessionPage();
        page.Run("log(document.open('about:blank', 'name', '')); log(document.body !== null);");

        Log(page).Should().Equal("null", "true");
    }

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void Write_on_a_document_without_a_browsing_context_builds_it_without_running_scripts()
    {
        using var page = new SessionPage();
        page.Run("""
            var doc = document.implementation.createHTMLDocument('');
            doc.write('<p id=a>a</p><script>window.ran = true<\/script>');
            doc.close();
            log(doc.getElementById('a').textContent);
            log(doc.readyState);
            log(typeof window.ran);
            """);

        Log(page).Should().Equal("a", "complete", "undefined");
    }

    // Appending each write to the text node by copying it allocates about
    // 40 GB for 200,000 writes. Linear appends stay far under the bound.
    private const long LinearWriteAllocationBound = 1L << 30;

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void Two_hundred_thousand_one_character_writes_cost_linear_work()
    {
        using var page = new SessionPage();
        var allocated = AllocatedWhile(() => page.Run("""
            document.open();
            document.write('<body>');
            for (var i = 0; i < 200000; i++) { document.write('x'); }
            document.close();
            log(document.body.textContent.length);
            log(document.body.childNodes.length);
            """));

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("200000", "1");
        allocated.Should().BeLessThan(LinearWriteAllocationBound);
    }

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void One_character_writes_under_a_mutation_observer_cost_linear_work()
    {
        using var page = new SessionPage();
        var allocated = AllocatedWhile(() => page.Run("""
            var records = 0;
            new MutationObserver(function (list) { records += list.length; })
                .observe(document, { characterData: true, childList: true, subtree: true });
            document.open();
            document.write('<body>');
            for (var i = 0; i < 200000; i++) { document.write('x'); }
            document.close();
            log(document.body.textContent.length);
            """));
        page.PumpUntilIdle();
        page.Run("log(records > 200000)");

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("200000", "true");
        allocated.Should().BeLessThan(LinearWriteAllocationBound);
    }

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void An_endless_write_loop_runs_until_the_script_budget_ends_it()
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        using var page = new SessionPage(budget.Token);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var allocated = AllocatedWhile(() =>
        {
            var run = () => page.Run("""
                document.open();
                document.write('<body>');
                while (true) { document.write('x'); }
                """);
            run.Should().Throw<OperationCanceledException>();
        });
        clock.Stop();

        var written = page.Document.Body!.TextContent.Length;
        written.Should().BeGreaterThan(1000);
        allocated.Should().BeLessThan(LinearWriteAllocationBound);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    // Moving a 3,000,000 character tail on each of 100,000 writes copies
    // 1.2 TB. Writes that leave the tail in place finish in about a second.
    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void Writes_before_a_long_unparsed_tail_leave_the_tail_in_place()
    {
        using var page = new SessionPage();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var allocated = AllocatedWhile(() => page.Run("""
            document.open();
            document.write('<body><script>for (var i = 0; i < 100000; i++) { document.write("x"); }<\/script>' + 'a'.repeat(3000000));
            document.close();
            log(document.body.lastChild.data.length);
            """));
        clock.Stop();

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("3100000");
        allocated.Should().BeLessThan(LinearWriteAllocationBound);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    [SpecFact]
    [Spec("html", OpenUrl, "8.4.1")]
    public void Open_from_its_own_currententrychange_event_does_not_nest_without_bound()
    {
        using var page = new SessionPage();
        page.Run("""
            var stop = false, depth = 0, maxDepth = 0;
            navigation.addEventListener('currententrychange', function () {
                if (stop) { return; }
                maxDepth = Math.max(maxDepth, ++depth);
                document.open();
                document.write('<p>nested</p>');
                depth--;
            });
            document.open();
            stop = true;
            document.open();
            document.write('<body><p>after</p>');
            log(maxDepth <= 32);
            log(document.body.textContent);
            """);

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("true", "after");
    }

    [SpecFact]
    [Spec("html", OpenUrl, "8.4.1")]
    public void Open_and_write_from_disconnectedCallback_do_not_nest_without_bound()
    {
        using var page = new SessionPage();
        page.Run("""
            var calls = 0, depth = 0, maxDepth = 0;
            customElements.define('x-a', class extends HTMLElement {
                disconnectedCallback() {
                    if (++calls > 100000) { return; }
                    maxDepth = Math.max(maxDepth, ++depth);
                    document.write('<x-a></x-a>');
                    document.open();
                    depth--;
                }
            });
            document.body.innerHTML = '<x-a></x-a>';
            document.open();
            document.write('<body><p>done</p>');
            log(maxDepth <= 32);
            log(document.body.lastChild.textContent);
            """);

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("true", "done");
    }

    [SpecFact]
    [Spec("html", WriteUrl, "8.4.3")]
    public void A_mutation_observer_that_writes_a_mutating_script_does_not_nest_without_bound()
    {
        using var page = new SessionPage();
        page.Run("""
            var deliveries = 0, depth = 0, maxDepth = 0;
            var observer = new MutationObserver(function () {
                if (++deliveries > 2000) { return; }
                maxDepth = Math.max(maxDepth, ++depth);
                document.write('<script>document.body.appendChild(document.createElement("i"))<\/script>');
                depth--;
            });
            document.open();
            document.write('<body>');
            observer.observe(document, { childList: true, subtree: true });
            document.body.appendChild(document.createElement('i'));
            """);
        page.PumpUntilIdle();
        page.Run("log(maxDepth <= 32); log(deliveries > 32)");

        page.Errors.Should().BeEmpty();
        Log(page).Should().Equal("true", "true");
    }

    // The session runs scripts on the calling thread.
    private static long AllocatedWhile(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // open() replaces the html element that SessionPage.Log reads.
    private static string[] Log(SessionPage page)
        => page.Document.DocumentElement?.GetAttribute("data-log")?.Split(';') ?? [];
}
