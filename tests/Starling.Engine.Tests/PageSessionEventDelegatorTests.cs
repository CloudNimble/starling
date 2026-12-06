// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;

namespace Starling.Engine.Tests;

/// <summary>
/// Host TypeTextAsync / ClickAsync against the gates Blazor's EventDelegator
/// (blazor.web.js) uses: document listeners, event.target instanceof Element,
/// composedPath(), own _blazorEvents_* expandos, and JSON.stringify of
/// parseChangeEvent / parseMouseEvent.
/// </summary>
[TestClass]
public sealed class PageSessionEventDelegatorTests
{
    // Blazor's EventDelegator listens on document, bails unless
    // event.target instanceof Element, then walks event.composedPath() looking
    // for an own `_blazorEvents_*` expando. @oninput / @onclick never fire unless
    // host TypeTextAsync / ClickAsync events pass those checks.
    private const string EventDelegatorScript = """
        <p id=log></p>
        <script>
        var key = '_blazorEvents_1';
        function installDelegator(eventName) {
          document.addEventListener(eventName, function (e) {
            if (!(e.target instanceof Element)) {
              document.getElementById('log').textContent = eventName + ':not-element';
              return;
            }
            var path = e.composedPath();
            var hit = false;
            for (var i = 0; i < path.length; i++) {
              if (Object.prototype.hasOwnProperty.call(path[i], key)
                  && path[i][key][eventName]) {
                hit = true;
                break;
              }
            }
            document.getElementById('log').textContent = [
              eventName,
              'targetEl=' + (e.target instanceof Element),
              'targetInput=' + (e.target instanceof HTMLInputElement),
              'ctor=' + Object.getPrototypeOf(e).constructor.name,
              'composed=' + e.composed,
              'path=' + path.length,
              'path0=' + (path[0] === e.target),
              'pathDoc=' + (path.indexOf(document) >= 0),
              'hasOwn=' + Object.prototype.hasOwnProperty.call(e.target, key),
              'hit=' + hit,
              'value=' + (e.target.value || '')
            ].join(' ');
          });
        }
        </script>
        """;

    // EventDelegator.createEventArgs for @oninput is parseChangeEvent, then
    // DotNet.invokeMethodAsync JSON.stringifies { value: element['value'] }.
    // For @onclick it is parseMouseEvent / parsePointerEvent, which reads
    // offsetX, pageX, movementX, … — a throwing getter aborts DispatchEvent.
    private const string CreateEventArgsScript = """
        <p id=args></p>
        <script>
        function parseChangeEvent(event) {
          var element = event.target;
          return { value: element['value'] };
        }
        function parseMouseEvent(event) {
          return {
            detail: event.detail,
            screenX: event.screenX, screenY: event.screenY,
            clientX: event.clientX, clientY: event.clientY,
            offsetX: event.offsetX, offsetY: event.offsetY,
            pageX: event.pageX, pageY: event.pageY,
            movementX: event.movementX, movementY: event.movementY,
            button: event.button, buttons: event.buttons,
            ctrlKey: event.ctrlKey, shiftKey: event.shiftKey,
            altKey: event.altKey, metaKey: event.metaKey,
            type: event.type
          };
        }
        function stringifyArgs(eventName, event) {
          try {
            var args = eventName === 'input' ? parseChangeEvent(event)
              : parseMouseEvent(event);
            return JSON.stringify(args);
          } catch (ex) {
            return 'THROW:' + (ex && ex.message ? ex.message : ex);
          }
        }
        </script>
        """;

    [TestMethod]
    public async Task Typed_text_reaches_a_document_event_delegator()
    {
        using var files = new Pages();
        var url = files.Write("delegator-input.html", """
            <input id=q>
            """ + EventDelegatorScript + """
            <script>
            var q = document.getElementById('q');
            q[key] = { input: true };
            installDelegator('input');
            </script>
            """);
        await using var session = new PageSession();
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.FocusAsync("#q");

        await session.TypeTextAsync("ap");

        var log = (await session.QueryAsync("#log")).Single().Text;
        log.Should().Contain("hit=true", because: log);
        log.Should().Contain("value=ap", because: log);
        log.Should().Contain("targetEl=true", because: log);
        log.Should().Contain("path0=true", because: log);
        (await session.QueryAsync("#q")).Single().Value.Should().Be("ap");
    }

    [TestMethod]
    public async Task Selector_click_reaches_a_document_event_delegator()
    {
        using var files = new Pages();
        var url = files.Write("delegator-click.html", """
            <button type=button id=opt data-option=Apple>Apple</button>
            """ + EventDelegatorScript + """
            <script>
            var opt = document.getElementById('opt');
            opt[key] = { click: true };
            installDelegator('click');
            </script>
            """);
        await using var session = new PageSession();
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();

        await session.ClickAsync("[data-option='Apple']");

        var log = (await session.QueryAsync("#log")).Single().Text;
        log.Should().Contain("hit=true", because: log);
        log.Should().Contain("targetEl=true", because: log);
        log.Should().Contain("path0=true", because: log);
    }

    [TestMethod]
    public async Task Typed_text_createEventArgs_json_includes_the_input_value()
    {
        using var files = new Pages();
        var url = files.Write("delegator-input-args.html", """
            <input id=q>
            """ + EventDelegatorScript + CreateEventArgsScript + """
            <script>
            var q = document.getElementById('q');
            q[key] = { input: true };
            document.addEventListener('input', function (e) {
              document.getElementById('args').textContent = stringifyArgs('input', e);
            });
            installDelegator('input');
            </script>
            """);
        await using var session = new PageSession();
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.FocusAsync("#q");

        await session.TypeTextAsync("ap");

        var args = (await session.QueryAsync("#args")).Single().Text;
        args.Should().NotContain("THROW:", because: args);
        args.Should().Contain("\"value\":\"ap\"", because: args);
    }

    [TestMethod]
    public async Task Selector_click_createEventArgs_json_serializes_mouse_fields()
    {
        using var files = new Pages();
        var url = files.Write("delegator-click-args.html", """
            <button type=button id=opt data-option=Apple>Apple</button>
            """ + EventDelegatorScript + CreateEventArgsScript + """
            <script>
            var opt = document.getElementById('opt');
            opt[key] = { click: true };
            document.addEventListener('click', function (e) {
              document.getElementById('args').textContent = stringifyArgs('click', e);
            });
            installDelegator('click');
            </script>
            """);
        await using var session = new PageSession();
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();

        await session.ClickAsync("[data-option='Apple']");

        var args = (await session.QueryAsync("#args")).Single().Text;
        args.Should().NotContain("THROW:", because: args);
        args.Should().Contain("\"type\":\"click\"", because: args);
        args.Should().Contain("\"button\":", because: args);
    }

    // Blazor setListener runs from a render batch on an already-open WebSocket.
    // Load does not wait for that. A timer past the two-second load clock budget
    // stands in: TypeTextAsync before AdvanceAsync misses the delegator.
    [TestMethod]
    public async Task Typed_text_reaches_a_delegator_armed_after_the_load_pump()
    {
        using var files = new Pages();
        var url = files.Write("delayed-delegator.html", """
            <input id=q>
            """ + EventDelegatorScript + """
            <script>
            setTimeout(function () {
              var q = document.getElementById('q');
              q[key] = { input: true };
              installDelegator('input');
            }, 2500);
            </script>
            """);
        await using var session = new PageSession();
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.FocusAsync("#q");
        await session.TypeTextAsync("x");
        (await session.QueryAsync("#log")).Single().Text.Should().BeEmpty();

        await session.AdvanceAsync(elapsedMs: 3000);
        await session.TypeTextAsync("ap");

        var log = (await session.QueryAsync("#log")).Single().Text;
        log.Should().Contain("hit=true", because: log);
        log.Should().Contain("value=xap", because: log);
        (await session.QueryAsync("#q")).Single().Value.Should().Be("xap");
    }

    private sealed class Pages : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "starling-delegator-" + Guid.NewGuid());

        public Pages() => System.IO.Directory.CreateDirectory(Directory);

        public string Write(string name, string html)
        {
            var path = Path.Combine(Directory, name);
            File.WriteAllText(path, "<!doctype html><html><body>" + html + "</body></html>");
            return new Uri(path).AbsoluteUri;
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
