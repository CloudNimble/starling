// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>Focus moves that host pointer input causes, and the focus fixup when the focused element goes away.</summary>
[TestClass]
public sealed class PageSessionFocusTests
{
    private const string FocusLog = """
        <p id=log></p>
        <script>
        var log = [];
        function name(n) { return n ? (n.id || n.localName) : 'null'; }
        ['focus', 'blur', 'focusin', 'focusout'].forEach(function (type) {
          document.addEventListener(type, function (e) {
            log.push(type + '@' + name(e.target) + '>' + name(e.relatedTarget) + ':' + name(document.activeElement)
              + (e.composed ? '' : ':uncomposed') + (e.isTrusted ? '' : ':untrusted'));
            document.getElementById('log').textContent = log.join(' ');
          }, true);
        });
        </script>
        """;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#focus-update-steps", "6.6.4")]
    [Spec("ui-events", "https://w3c.github.io/uievents/#events-focusevent-event-order")]
    public async Task A_press_focuses_the_nearest_focusable_ancestor_and_blurs_on_a_plain_area()
    {
        using var files = new Pages();
        var url = files.Write("focus.html", """
            <style>html,body{margin:0}button,input,div{display:block;width:100px;height:30px;margin:0;padding:0;border:0}</style>
            <button id=b><span id=s>go</span></button><input id=i><div id=plain>x</div>
            """ + FocusLog);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();

        await session.ClickAsync(5, 5);
        await session.ClickAsync(5, 45);
        await session.ClickAsync(5, 75);

        (await session.QueryAsync("#log")).Single().Text.Should().Be(string.Join(' ',
            "focus@b>null:b",
            "focusin@b>null:b",
            "blur@b>i:body",
            "focusout@b>i:body",
            "focus@i>b:i",
            "focusin@i>b:i",
            "blur@i>null:body",
            "focusout@i>null:body"));
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/forms.html#the-label-element", "4.10.4")]
    public async Task Clicking_a_label_focuses_its_control_and_forwards_a_trusted_click()
    {
        using var files = new Pages();
        var url = files.Write("label.html", """
            <style>html,body{margin:0}label{display:block;height:30px}</style>
            <label id=l for=i>Name</label><input id=i>
            <script>
            document.getElementById('i').addEventListener('click', function (e) { document.title = 'click:' + e.isTrusted; });
            </script>
            """ + FocusLog);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();

        var state = await session.ClickAsync(5, 5);

        state.Value.Title.Should().Be("click:true");
        (await session.QueryAsync("#log")).Single().Text.Should().Be("focus@i>null:i focusin@i>null:i");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/infrastructure.html#dom-trees", "2.1.6")]
    public async Task Removing_the_focused_element_returns_focus_to_the_body_without_blur()
    {
        using var files = new Pages();
        var url = files.Write("remove.html", """
            <input id=i>
            <script>
            document.getElementById('i').addEventListener('focus', function () {
              setTimeout(function () { document.getElementById('i').remove(); }, 10);
            });
            </script>
            """ + FocusLog);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.FocusAsync("#i");
        await session.AdvanceAsync(100);

        var type = () => session.TypeTextAsync("x");

        await type.Should().ThrowExactlyAsync<NoTextControlFocusedException>();
        (await session.QueryAsync("#log")).Single().Text.Should().Be("focus@i>null:i focusin@i>null:i");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#update-the-rendering", "8.1.7.3")]
    [DataRow("disabled", "")]
    [DataRow("hidden", "")]
    public async Task A_focused_control_that_stops_being_focusable_is_blurred_at_the_next_frame(string attribute, string value)
    {
        using var files = new Pages();
        var url = files.Write("fixup.html", $$"""
            <input id=i>
            <script>
            document.getElementById('i').addEventListener('focus', function () {
              setTimeout(function () { document.getElementById('i').setAttribute('{{attribute}}', '{{value}}'); }, 10);
            });
            </script>
            """ + FocusLog);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.FocusAsync("#i");

        await session.AdvanceAsync(100);
        await session.AdvanceAsync(116);

        (await session.QueryAsync("#log")).Single().Text.Should().Be(
            "focus@i>null:i focusin@i>null:i blur@i>null:body focusout@i>null:body");
    }

    private sealed class Pages : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "starling-page-focus-" + Guid.NewGuid());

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
