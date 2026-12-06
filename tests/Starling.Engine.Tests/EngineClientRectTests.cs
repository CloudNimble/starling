// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// CSSOM View geometry that script reads from a live page: client rects in
/// viewport coordinates under document and nested scrolling, per-fragment
/// rects of inline boxes and text ranges, and the APIs derived from them.
/// Each page writes what it read into <c>document.title</c>.
/// </summary>
[TestClass]
public sealed class EngineClientRectTests
{
    private const string Script = """
        function f(n) { return Math.round(n * 100) / 100; }
        function r(b) { return f(b.left) + ',' + f(b.top) + ',' + f(b.width) + ',' + f(b.height); }
        function $(id) { return document.getElementById(id); }
        """;

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-element-getboundingclientrect", "7")]
    public async Task getBoundingClientRect_is_relative_to_the_scrolled_viewport()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:0;height:3000px}</style>
            <div id=a style="position:absolute;left:10px;top:300px;width:50px;height:40px"></div>
            <div id=fixed style="position:fixed;left:20px;top:30px;width:10px;height:10px"></div>
            <script>
            window.scrollTo(5, 100);
            document.title = 'a=' + r($('a').getBoundingClientRect()) + ' fixed=' + r($('fixed').getBoundingClientRect())
                + ' scroll=' + window.scrollX + ',' + window.scrollY + ',' + window.pageYOffset;
            </script>
            """, width: 400, height: 300);

        title.Should().Be("a=10,200,50,40 fixed=20,30,10,10 scroll=0,100,100");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-element-getclientrects", "7")]
    public async Task Client_rects_inside_a_scrolled_container_subtract_its_offset_and_are_not_clipped()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:0}</style>
            <div id=outer style="height:20px"></div>
            <div id=sc style="overflow:auto;width:100px;height:100px;border:5px solid">
              <div style="height:150px"></div>
              <div id=t style="height:300px"></div>
            </div>
            <script>
            $('sc').scrollTop = 120;
            document.title = 't=' + r($('t').getBoundingClientRect()) + ' n=' + $('t').getClientRects().length
                + ' offsetTop=' + $('t').offsetTop;
            </script>
            """, width: 400, height: 300);

        // 20 (spacer) + 5 (border) + 150 (sibling) - 120 (scroll) = 55; the
        // rect keeps its full height although the scroller clips it.
        title.Should().Be("t=5,55,100,300 n=1 offsetTop=175");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-element-getclientrects", "7")]
    public async Task Inline_element_reports_one_rect_per_line_fragment()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:8px;font:16px/20px sans-serif}p{margin:0 0 8px}</style>
            <p>before <span id=s>inline span</span> after</p>
            <p style="width:120px">before <span id=w>a span that wraps over lines</span></p>
            <script>
            var s = $('s').getBoundingClientRect(), w = $('w').getClientRects(), wb = $('w').getBoundingClientRect();
            var lines = [];
            for (var i = 0; i < w.length; i++) lines.push(r(w[i]));
            document.title = [
                's.left>8=' + (s.left > 8), 's.width>0=' + (s.width > 0), 's.height>0=' + (s.height > 0),
                's.n=' + $('s').getClientRects().length,
                'offsetLeft=' + ($('s').offsetLeft === Math.round(s.left)), 'offsetWidth=' + ($('s').offsetWidth === Math.round(s.width)),
                'w.n=' + w.length,
                'w.first.left>8=' + (w[0].left > 8), 'w.second.left=' + f(w[1].left),
                'union.left=' + f(wb.left), 'union.top=' + f(wb.top) + '/' + f(w[0].top),
                'union.bottom=' + (f(wb.bottom) === f(w[w.length - 1].bottom)),
                'w.offsetLeft=' + ($('w').offsetLeft === Math.round(w[0].left)),
            ].join(' ');
            </script>
            """, width: 800, height: 600);

        title.Should().Contain("s.left>8=true s.width>0=true s.height>0=true s.n=1 offsetLeft=true offsetWidth=true");
        title.Should().Contain("w.n=3 w.first.left>8=true w.second.left=8 union.left=8");
        title.Should().Contain("union.bottom=true w.offsetLeft=true");
        title.Should().MatchRegex(@"union\.top=(?<t>[\d.]+)/\k<t> ");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-element-getclientrects", "7")]
    public async Task Inline_element_around_a_replaced_element_and_display_none_element()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:8px;font:16px/20px sans-serif}</style>
            <div>x <a id=a href="#"><img id=img style="width:30px;height:30px;vertical-align:top"></a></div>
            <div id=none style="display:none">hidden</div>
            <script>
            var a = $('a').getBoundingClientRect(), img = $('img').getBoundingClientRect();
            document.title = 'a.n=' + $('a').getClientRects().length + ' a.left=' + (f(a.left) === f(img.left))
                + ' a.width=' + (f(a.width) === f(img.width)) + ' none.n=' + $('none').getClientRects().length
                + ' none=' + r($('none').getBoundingClientRect());
            </script>
            """, width: 800, height: 600);

        title.Should().Be("a.n=1 a.left=true a.width=true none.n=0 none=0,0,0,0");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-range-getclientrects", "9")]
    public async Task Range_rects_cover_only_the_selected_characters_with_the_text_height()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:8px}#d{width:100px;font:16px/20px sans-serif}</style>
            <div id=d>aaaa bbbb cccc dddd eeee ffff</div>
            <script>
            var t = $('d').firstChild, range = document.createRange();
            range.selectNodeContents(t);
            var whole = range.getClientRects(), wholeBox = range.getBoundingClientRect();
            range.setStart(t, 0); range.setEnd(t, 2);
            var aa = range.getClientRects(), aaBox = range.getBoundingClientRect();
            range.setStart(t, 5); range.setEnd(t, 9);
            var bb = range.getBoundingClientRect();
            document.title = [
                'whole.n=' + whole.length, 'aa.n=' + aa.length,
                'aa.left=' + f(aaBox.left), 'aa.narrower=' + (aaBox.width < whole[0].width / 4),
                'bb.after=' + (bb.left > aaBox.right), 'bb.top=' + (f(bb.top) === f(aaBox.top)),
                'height<20=' + (aaBox.height < 20 && aaBox.height > 14),
                'wholeBox.height<60=' + (wholeBox.height < 60),
            ].join(' ');
            </script>
            """, width: 800, height: 600);

        title.Should().Be("whole.n=3 aa.n=1 aa.left=8 aa.narrower=true bb.after=true bb.top=true height<20=true wholeBox.height<60=true");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-mouseevent-offsetx", "10")]
    public async Task MouseEvent_offsetX_and_offsetY_use_the_scrolled_target_position()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:0;height:3000px}</style>
            <div id=t style="position:absolute;left:40px;top:500px;width:100px;height:100px;border:2px solid"></div>
            <script>
            window.scrollTo(0, 450);
            var seen = '';
            $('t').addEventListener('click', function (e) { seen = e.offsetX + ',' + e.offsetY; });
            $('t').dispatchEvent(new MouseEvent('click', { clientX: 52, clientY: 72 }));
            document.title = 'offset=' + seen;
            </script>
            """, width: 400, height: 300);

        // The padding edge sits at (42, 502) in the document and (42, 52) in the viewport.
        title.Should().Be("offset=10,20");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-document-elementfrompoint", "5")]
    public async Task elementFromPoint_finds_content_scrolled_inside_a_container()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:0}</style>
            <div id=sc style="overflow:auto;width:100px;height:100px">
              <div id=top style="height:150px"></div>
              <div id=low style="height:150px"></div>
            </div>
            <script>
            $('sc').scrollTop = 120;
            document.title = 'at=' + document.elementFromPoint(10, 50).id;
            </script>
            """, width: 400, height: 300);

        title.Should().Be("at=low");
    }

    [SpecFact]
    [Spec("cssom-view", "https://drafts.csswg.org/cssom-view/#dom-element-scrollintoview", "7")]
    public async Task scrollIntoView_aligns_through_nested_scrollers_and_the_viewport()
    {
        var title = await TitleAfterLoadAsync("""
            <style>body{margin:0;height:3000px}</style>
            <div style="height:1000px"></div>
            <div id=sc style="overflow:auto;width:100px;height:100px">
              <div style="height:400px"></div>
              <div id=t style="height:20px"></div>
              <div style="height:400px"></div>
            </div>
            <script>
            $('t').scrollIntoView({ block: 'start' });
            var start = $('sc').scrollTop + '/' + window.scrollY + '/' + f($('t').getBoundingClientRect().top);
            $('t').scrollIntoView({ block: 'end' });
            var end = f($('t').getBoundingClientRect().bottom);
            $('t').scrollIntoView({ block: 'center' });
            var center = f($('t').getBoundingClientRect().top);
            document.title = 'start=' + start + ' end=' + end + ' center=' + center;
            </script>
            """, width: 400, height: 300);

        // End: the scroller aligns t's bottom with its port bottom (sc top +
        // 100), then the viewport aligns that with its own bottom (300).
        title.Should().Be("start=400/1000/0 end=300 center=140");
    }

    [TestMethod]
    public async Task Lazy_load_observer_fires_after_the_host_or_script_scrolls_the_target_into_view()
    {
        using var files = new Pages();
        var url = files.Write("lazy.html", """
            <style>body{margin:0}.spacer{height:2000px}.t{height:50px}</style>
            <div class=spacer></div><div id=host class=t></div>
            <div class=spacer></div><div id=script class=t></div>
            <script>
            var log = [];
            var io = new IntersectionObserver(function (entries) {
              entries.forEach(function (e) { log.push(e.target.id + ':' + e.isIntersecting); });
              document.title = log.join(' ');
            });
            io.observe(document.getElementById('host'));
            io.observe(document.getElementById('script'));
            document.addEventListener('click', function () { window.scrollTo(0, 3900); });
            </script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(200, 200), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.AdvanceAsync(0);
        (await session.GetStateAsync()).Title.Should().Be("host:false script:false");

        await session.ScrollToAsync(0, 1900);
        await session.AdvanceAsync(16);
        (await session.GetStateAsync()).Title.Should().Be("host:false script:false host:true");

        await session.ClickAsync(10, 10);
        await session.AdvanceAsync(32);
        (await session.GetStateAsync()).Title.Should().Be("host:false script:false host:true host:false script:true");
    }

    [SpecFact]
    [Spec("intersection-observer", "https://w3c.github.io/IntersectionObserver/#calculate-intersection-rect-algo", "3.2.8")]
    public async Task Observer_clips_by_each_ancestor_scroller_up_to_an_element_root()
    {
        using var files = new Pages();
        var url = files.Write("io.html", """
            <style>body{margin:0} div{box-sizing:border-box}</style>
            <div id=root style="overflow:hidden;width:100px;height:100px;border:5px solid;position:relative">
              <div id=clip style="overflow:hidden;width:50px;height:50px">
                <div id=part style="margin:40px 0 0 40px;width:40px;height:40px"></div>
                <div id=hidden style="width:40px;height:40px"></div>
                <div id=escape style="position:absolute;left:60px;top:60px;width:10px;height:10px"></div>
              </div>
            </div>
            <script>
            function f(n) { return Math.round(n * 100) / 100; }
            function r(b) { return f(b.left) + ',' + f(b.top) + ',' + f(b.width) + ',' + f(b.height); }
            var log = {};
            var io = new IntersectionObserver(function (entries) {
              entries.forEach(function (e) {
                log[e.target.id] = e.isIntersecting + ' ' + f(e.intersectionRatio) + ' ' + r(e.intersectionRect);
                log.root = r(e.rootBounds);
              });
              document.title = ['part', 'hidden', 'escape', 'root'].map(function (k) { return k + '=' + log[k]; }).join(' | ');
            }, { root: document.getElementById('root') });
            ['part', 'hidden', 'escape'].forEach(function (id) { io.observe(document.getElementById(id)); });
            </script>
            """);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(300, 300), 16));
        (await session.NavigateAsync(url)).IsOk.Should().BeTrue();
        await session.AdvanceAsync(16);

        // part (45..85) is cut to clip's 5..55 box; hidden sits below clip's
        // bottom; escape's containing block is the root, so clip does not cut
        // it. The root bounds are root's padding box.
        (await session.GetStateAsync()).Title.Should().Be(
            "part=true 0.06 45,45,10,10 | hidden=false 0 0,0,0,0 | escape=true 1 65,65,10,10 | root=5,5,90,90");
    }

    private static async Task<string?> TitleAfterLoadAsync(string body, int width, int height)
    {
        using var files = new Pages();
        var url = files.Write("page.html", "<script>" + Script + "</script>" + body);
        await using var session = new PageSession(new RenderOptions(new ViewportSize(width, height), 16));
        var loaded = await session.NavigateAsync(url);
        loaded.IsOk.Should().BeTrue();
        return loaded.Value.Title;
    }

    private sealed class Pages : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "starling-client-rects-" + Guid.NewGuid());

        public Pages() => System.IO.Directory.CreateDirectory(Directory);

        public string Write(string name, string html)
        {
            var path = Path.Combine(Directory, name);
            File.WriteAllText(path, "<!doctype html><html><head></head><body>" + html + "</body></html>");
            return new Uri(path).AbsoluteUri;
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
