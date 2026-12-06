// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Dom;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// The page's pixel budget as script meets it: each kind of canvas pixel
/// buffer fails as its standard says once the budget is full, and each
/// release path gives the room back. A canvas bitmap costs 8 bytes a pixel
/// (its pixels and one snapshot), the rest 4.
/// </summary>
[TestClass]
public sealed class CanvasPixelBudgetTests
{
    private const string Canvas = "https://html.spec.whatwg.org/multipage/canvas.html";
    private const string Bitmaps = "https://html.spec.whatwg.org/multipage/imagebitmap-and-animations.html";

    // 16 by 16 images of 1024 bytes, one for each src. Holders that share
    // an image's pixels are charged for them once.
    private static readonly Dictionary<string, DecodedImage> Images = new[] { "a.png", "b.png", "c.png" }
        .ToDictionary(static src => src, static _ => DecodedImage.FromBuffer(16, 16, Enumerable.Repeat((byte)255, 16 * 16 * 4).ToArray()));

    private static CanvasImageState.Available Resolve(Element image) =>
        new CanvasImageState.Available(new CanvasImage(Images[image.GetAttribute("src")!], OriginClean: true));

    private static SessionPage Page(long budget) => new(new PixelBudget(budget), Resolve);

    private const string Helpers = """
        function pixel(ctx) { return Array.from(ctx.getImageData(0, 0, 1, 1).data).join(','); }
        function drawn(width, height) {
          var c = document.createElement('canvas'); c.width = width; c.height = height;
          var ctx = c.getContext('2d'); ctx.fillStyle = 'red'; ctx.fillRect(0, 0, width, height);
          return ctx;
        }
        function attempt(f) { try { f(); return 'ok'; } catch (e) { return e.name; } }
        function image(src) { var i = new Image(); i.src = src; return i; }
        var img = image('a.png'), imgB = image('b.png'), imgC = image('c.png');
        """;

    // A worker served from a data: URL, so no request leaves the process. It
    // logs the size of each buffer the page sends it.
    private const string EchoWorker = """
        var worker = new Worker('data:text/javascript,onmessage%20%3D%20function%20(e)%20%7B%20postMessage(e.data.byteLength)%3B%20%7D%3B');
        worker.onmessage = function (e) { log('worker:' + e.data); };
        """;

    [SpecFact]
    [Spec("html", Canvas + "#concept-canvas-set-bitmap-dimensions", "4.12.5")]
    public void A_canvas_past_the_budget_draws_nothing_until_a_resize_frees_room()
    {
        // Two 32 by 32 bitmaps and a few one-pixel reads.
        using var page = Page(2 * 32 * 32 * 8 + 64);
        page.Run(Helpers + """
            var a = drawn(32, 32), b = drawn(32, 32), c = drawn(32, 32);
            var full = [pixel(a), pixel(b), pixel(c)];
            a.canvas.width = 8;
            c.fillRect(0, 0, 32, 32);
            log(full.join('|') + '/' + pixel(c));
            """);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("255,0,0,255|255,0,0,255|0,0,0,0/255,0,0,255");
    }

    [SpecFact]
    [Spec("html", Canvas + "#dom-offscreencanvas-transfertoimagebitmap", "4.12.5.3")]
    public void Transferring_an_offscreen_bitmap_moves_its_charge_and_closing_it_returns_the_charge()
    {
        // One 16 by 16 offscreen bitmap, or that bitmap's transferred pixels and one more holder.
        using var page = Page(16 * 16 * 8 + 64);
        page.Run(Helpers + """
            var oc = new OffscreenCanvas(16, 16), ctx = oc.getContext('2d');
            ctx.fillStyle = 'red'; ctx.fillRect(0, 0, 16, 16);
            var bitmap = oc.transferToImageBitmap();
            var out = [bitmap.width];
            createImageBitmap(img).then(function (second) {
              out.push(second.width);
              ctx.fillRect(0, 0, 16, 16);
              out.push(pixel(ctx));
              bitmap.close(); second.close();
              ctx.fillRect(0, 0, 16, 16);
              out.push(pixel(ctx));
              log(out.join('|'));
            }, function (e) { log(e.name); });
            """);
        page.PumpUntilIdle();

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("16|16|0,0,0,0|255,0,0,255");
    }

    [SpecFact]
    [Spec("html", Bitmaps + "#dom-createimagebitmap", "8.10")]
    public async Task Image_bitmaps_past_the_budget_reject_with_InvalidStateError_and_a_shared_image_is_charged_once()
    {
        using var page = Page(2 * 16 * 16 * 4);
        page.Run(Helpers + """
            var kept = [];
            function make(source) { return createImageBitmap(source).then(function (b) { kept.push(b); return 'ok'; }, function (e) { return e.name; }); }
            (async function () {
              var results = [await make(img), await make(imgB), await make(img), await make(imgC)];
              var crop = await createImageBitmap(img, 0, 0, 4, 4).then(function () { return 'ok'; }, function (e) { return e.name; });
              kept[0].close();
              results.push(crop, await make(imgC));
              kept[2].close();
              results.push(await make(imgC));
              log(results.join('|'));
            })();
            """);
        await page.PumpUntilLogged(1);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("ok|ok|ok|InvalidStateError|InvalidStateError|InvalidStateError|ok");
    }

    [SpecFact]
    [Spec("html", Bitmaps + "#dom-imagebitmap-close", "8.10")]
    public async Task Closing_each_bitmap_lets_a_loop_far_past_the_budget_succeed()
    {
        using var page = Page(16 * 16 * 4);
        page.Run(Helpers + """
            (async function () {
              var made = 0;
              for (var i = 0; i < 500; i++) {
                var b = await createImageBitmap(img, 0, 0, 16, 16);
                made += b.width === 16 ? 1 : 0;
                b.close();
              }
              log(made);
            })();
            """);
        await page.PumpUntilLogged(1);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("500");
    }

    [SpecFact]
    [Spec("html", Canvas + "#initialize-an-imagedata", "4.12.5.1.17")]
    public async Task Image_data_past_the_budget_throws_RangeError_and_a_transfer_returns_its_charge()
    {
        // One 16 by 16 image data, a 1 by 1 canvas and a one-pixel read.
        using var page = Page(16 * 16 * 4 + 8 + 4);
        page.Run(Helpers + EchoWorker + """
            var ctx = drawn(1, 1);
            var data = new ImageData(16, 16);
            var out = [attempt(function () { new ImageData(16, 16); }),
                       attempt(function () { ctx.createImageData(16, 16); }),
                       attempt(function () { ctx.createImageData(data); }),
                       attempt(function () { ctx.getImageData(0, 0, 16, 16); }),
                       attempt(function () { ctx.getImageData(0, 0, 1, 1); })];
            worker.postMessage(data.data.buffer, [data.data.buffer]);
            out.push(data.data.length, attempt(function () { new ImageData(16, 16); }));
            log(out.join('|'));
            """);
        await page.PumpUntilLogged(2);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("RangeError|RangeError|RangeError|RangeError|ok|0|ok", "worker:1024");
    }

    [SpecFact]
    [Spec("html", Canvas + "#dom-context-2d-createpattern", "4.12.5.1.8")]
    public void A_pattern_past_the_budget_is_null_and_a_shared_image_is_charged_once()
    {
        using var page = Page(16 * 16 * 4);
        page.Run(Helpers + """
            var ctx = document.createElement('canvas').getContext('2d');
            var first = ctx.createPattern(img, 'repeat');
            var again = ctx.createPattern(img, 'no-repeat');
            var other = ctx.createPattern(imgB, 'repeat');
            log([first instanceof CanvasPattern, again instanceof CanvasPattern, String(other)].join('|'));
            """);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("true|true|null");
    }

    [SpecFact]
    [Spec("html", Canvas + "#concept-canvas-set-bitmap-dimensions", "4.12.5")]
    public void Dropped_canvases_bitmaps_and_patterns_are_collected_when_the_budget_runs_out()
    {
        // Room for one of each kind at a time.
        using var page = Page(32 * 32 * 8 + 16 * 16 * 4 * 2 + 64);
        page.Run(Helpers + """
            var ok = 0;
            for (var i = 0; i < 200; i++) {
              var ctx = drawn(32, 32);
              var pattern = ctx.createPattern(img, 'repeat');
              ok += pixel(ctx) === '255,0,0,255' && pattern !== null ? 1 : 0;
              ctx = pattern = null;
            }
            (async function () {
              var made = 0;
              for (var j = 0; j < 200; j++) {
                made += (await createImageBitmap(img, 0, 0, 16, 16)).width === 16 ? 1 : 0;
              }
              log(ok + '|' + made);
            })();
            """);
        page.PumpUntilIdle();

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("200|200");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/document-sequences.html#destroy-a-child-navigable", "7.3.1.3")]
    public void Removing_a_frame_returns_what_its_canvases_and_bitmaps_held()
    {
        using var page = Page(16 * 16 * 8 + 64);
        page.Run(Helpers + """
            var frame = document.createElement('iframe');
            document.body.appendChild(frame);
            var inner = frame.contentWindow.document.createElement('canvas');
            inner.width = 16; inner.height = 16;
            var innerCtx = inner.getContext('2d');
            innerCtx.fillRect(0, 0, 16, 16);
            var before = pixel(drawn(16, 16));
            frame.remove();
            log(before + '|' + pixel(drawn(16, 16)));
            """);

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("0,0,0,0|255,0,0,255");
    }

    [TestMethod]
    public async Task Transferring_image_data_returns_its_charge_at_once()
    {
        var pixels = new PixelBudget(1 << 20);
        using var page = new SessionPage(pixels, Resolve);
        page.Run(EchoWorker + """
            var data = new ImageData(16, 16);
            worker.postMessage(data.data.buffer, [data.data.buffer]);
            """);
        var usedAfterTransfer = pixels.UsedBytes;
        await page.PumpUntilLogged(1);

        usedAfterTransfer.Should().Be(0);
        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("worker:1024");
    }

    [TestMethod]
    public void Draws_on_a_canvas_that_cannot_allocate_do_not_each_force_a_collection()
    {
        using var page = Page(16 * 16 * 8 + 64);
        page.Run(Helpers + "var held = drawn(16, 16), starved = drawn(16, 16).canvas;");
        var before = GC.CollectionCount(2);
        page.Run("""
            var ctx = starved.getContext('2d');
            for (var i = 0; i < 2000; i++) { ctx.fillRect(0, 0, 16, 16); }
            log(pixel(held) + '|' + pixel(ctx));
            """);
        var collections = GC.CollectionCount(2) - before;

        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("255,0,0,255|0,0,0,0");
        collections.Should().BeLessThan(20);
    }

    [TestMethod]
    public void Disposing_the_page_returns_its_whole_charge()
    {
        var pixels = new PixelBudget(1 << 20);
        using (var page = new SessionPage(pixels, Resolve))
        {
            page.Run(Helpers + """
                var frame = document.createElement('iframe');
                document.body.appendChild(frame);
                var inner = frame.contentWindow.document.createElement('canvas');
                inner.getContext('2d').fillRect(0, 0, 10, 10);
                var kept = [drawn(32, 32), new ImageData(8, 8), drawn(4, 4).getImageData(0, 0, 4, 4), drawn(2, 2).createPattern(img, 'repeat')];
                var oc = new OffscreenCanvas(8, 8); oc.getContext('2d').fillRect(0, 0, 8, 8);
                createImageBitmap(img).then(function (b) { kept.push(b); log('ready'); });
                """);
            page.PumpUntilIdle();
            page.Log.Should().Equal("ready");
            pixels.UsedBytes.Should().BePositive();
        }

        pixels.UsedBytes.Should().Be(0);
    }

    [TestMethod]
    public void Each_page_has_its_own_budget()
    {
        // One 16 by 16 bitmap and two one-pixel reads each.
        using var first = Page(16 * 16 * 8 + 8);
        using var second = Page(16 * 16 * 8 + 8);
        const string Fill = Helpers + "var x = drawn(16, 16), y = drawn(16, 16); log(pixel(x) + '|' + pixel(y));";
        first.Run(Fill);
        second.Run(Fill);

        first.Log.Should().Equal("255,0,0,255|0,0,0,0");
        second.Log.Should().Equal("255,0,0,255|0,0,0,0");
    }
}
