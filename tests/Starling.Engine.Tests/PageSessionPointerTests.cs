// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>The events and default actions of host pointer, mouse and wheel input.</summary>
[TestClass]
public sealed class PageSessionPointerTests
{
    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-document", "4.5 get the parent")]
    public async Task Host_input_events_reach_window_listeners_in_capture_and_bubble()
    {
        using var files = new Pages();
        var url = files.Write("window.html", """
            <style>html,body{margin:0}input{display:block;width:100px;height:30px;margin:0;border:0;padding:0}</style>
            <input id=a><div id=box style="width:100px;height:100px"></div>
            <script>
            var seen = {};
            ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click', 'pointermove', 'mousemove',
             'keydown', 'keyup', 'beforeinput', 'input', 'focusin', 'focusout'].forEach(function (type) {
              window.addEventListener(type, function () { seen[type] = (seen[type] || '') + 'c'; report(); }, true);
              window.addEventListener(type, function () { seen[type] = (seen[type] || '') + 'b'; report(); });
            });
            function report() {
              document.title = Object.keys(seen).sort().map(function (k) { return k + ':' + seen[k].slice(0, 2); }).join(' ');
            }
            </script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();

        await session.ClickAsync(5, 5);
        await session.TypeTextAsync("x");
        await session.MoveAsync(5, 60);
        var state = (await session.ClickAsync(5, 60)).Value;

        state.Title.Should().Be(string.Join(' ',
            "beforeinput:cb", "click:cb", "focusin:cb", "focusout:cb", "input:cb", "keydown:cb", "keyup:cb",
            "mousedown:cb", "mousemove:cb", "mouseup:cb", "pointerdown:cb", "pointermove:cb", "pointerup:cb"));
    }

    private sealed class Pages : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "starling-page-pointer-" + Guid.NewGuid());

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
