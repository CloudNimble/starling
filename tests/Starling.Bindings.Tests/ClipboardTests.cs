// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.Events;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary><c>ClipboardEvent</c>, <c>ClipboardItem</c> and <c>navigator.clipboard</c>
/// over the session's own clipboard.</summary>
[TestClass]
public sealed class ClipboardTests
{
    private const string Clipboard = "https://w3c.github.io/clipboard-apis/";

    [SpecFact]
    [Spec("clipboard-apis", Clipboard + "#clipboard-event-interfaces", "5.1 ClipboardEvent interface")]
    public void ClipboardEvent_carries_its_DataTransfer()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            var e = new ClipboardEvent('paste', { clipboardData: dt, bubbles: true });
            log([e instanceof Event, e.type, e.bubbles, e.clipboardData === dt, new ClipboardEvent('copy').clipboardData].join('|'));
            try { new ClipboardEvent('copy', { clipboardData: {} }); } catch (err) { log(err.name); }
            try { new ClipboardEvent(); } catch (err) { log(err.name); }
            """);

        page.Log.Should().Equal("true|paste|true|true|", "TypeError", "TypeError");
    }

    [SpecFact]
    [Spec("clipboard-apis", Clipboard + "#dom-clipboarditem-clipboarditem", "6.2 ClipboardItem")]
    public void ClipboardItem_validates_its_record_and_lists_its_types()
    {
        using var page = new SessionPage();
        page.Run("""
            var item = new ClipboardItem({ 'text/plain': 'hi', 'web text/custom': Promise.resolve('c') }, { presentationStyle: 'inline' });
            log([item.types.join(','), item.types === item.types, Object.isFrozen(item.types), item.presentationStyle,
                 new ClipboardItem({ 'text/html': '' }).presentationStyle].join('|'));
            try { new ClipboardItem({}); } catch (e) { log('empty ' + e.name); }
            try { new ClipboardItem({ 'not a mime': 'x' }); } catch (e) { log('mime ' + e.name); }
            try { new ClipboardItem({ 'text/plain': 'x' }, { presentationStyle: 'other' }); } catch (e) { log('style ' + e.name); }
            """);

        page.Log.Should().Equal("text/plain,web text/custom|true|true|inline|unspecified", "empty TypeError", "mime TypeError", "style TypeError");
    }

    [SpecFact]
    [Spec("clipboard-apis", Clipboard + "#dom-clipboarditem-gettype", "6.2 ClipboardItem")]
    public void GetType_gives_a_blob_or_rejects()
    {
        using var page = new SessionPage();
        page.Run("""
            var blob = new Blob(['<b>'], { type: 'text/html' });
            var item = new ClipboardItem({ 'text/plain': Promise.resolve('hé'), 'text/html': blob, 'image/png': Promise.reject(new Error('no')) });
            item.getType('text/plain').then(function (b) { return b.text().then(function (t) { log(['plain', b.type, t, b.size].join('|')); }); });
            item.getType('text/html').then(function (b) { log('html ' + (b === blob)); });
            item.getType('image/png').then(null, function (e) { log('png ' + e.name); });
            item.getType('text/csv').then(null, function (e) { log('csv ' + e.name); });
            item.getType('bad').then(null, function (e) { log('bad ' + e.name); });
            log([ClipboardItem.supports('text/plain'), ClipboardItem.supports('image/svg+xml'), ClipboardItem.supports('web a/b'),
                 ClipboardItem.supports('text/csv'), ClipboardItem.supports('web nonsense')].join('|'));
            """);
        page.PumpUntilIdle();

        page.Log.Should().BeEquivalentTo(
            "true|true|true|false|false", "plain|text/plain|hé|3", "html true", "png NotFoundError", "csv NotFoundError", "bad TypeError");
    }

    [SpecFact]
    [Spec("clipboard-apis", Clipboard + "#check-clipboard-write-permission", "9.2.1 Check clipboard write permission")]
    public void Clipboard_access_without_a_user_gesture_is_not_allowed()
    {
        using var page = new SessionPage();
        page.Run("""
            log([navigator.clipboard instanceof Clipboard, navigator.clipboard instanceof EventTarget, navigator.clipboard === navigator.clipboard].join('|'));
            navigator.clipboard.writeText('x').then(null, function (e) { log('writeText ' + e.name); });
            navigator.clipboard.readText().then(null, function (e) { log('readText ' + e.name); });
            navigator.clipboard.read().then(null, function (e) { log('read ' + e.name); });
            navigator.clipboard.write([new ClipboardItem({ 'text/plain': 'x' })]).then(null, function (e) { log('write ' + e.name); });
            """);
        page.PumpUntilIdle();

        page.Log.Should().BeEquivalentTo("true|true|true", "writeText NotAllowedError", "readText NotAllowedError", "read NotAllowedError", "write NotAllowedError");
    }

    [SpecFact]
    [Spec("clipboard-apis", Clipboard + "#dom-clipboard-writetext", "8.2.4 writeText(data)")]
    public void Text_written_during_a_gesture_reads_back()
    {
        using var page = new SessionPage();
        page.Run("""
            navigator.clipboard.readText().then(null, function (e) { log('before ' + e.name); });
            document.documentElement.addEventListener('mousedown', function () {
              navigator.clipboard.writeText('copied ✓').then(function () {
                return navigator.clipboard.readText();
              }).then(function (t) { log('read ' + t); });
            });
            """);
        page.PumpUntilIdle();
        Gesture(page);
        page.PumpUntilIdle();

        page.Log.Should().Equal("before NotAllowedError", "read copied ✓");
    }

    [SpecFact]
    [Spec("clipboard-apis", Clipboard + "#dom-clipboard-write", "8.2.3 write(data)")]
    public void Items_written_during_a_gesture_read_back_as_ClipboardItems()
    {
        using var page = new SessionPage();
        page.Run("""
            document.documentElement.addEventListener('mousedown', function () {
              var html = new Blob(['<i>x</i>'], { type: 'text/html' });
              navigator.clipboard.write([new ClipboardItem({ 'text/plain': Promise.resolve('x'), 'text/html': html })])
                .then(function () { return navigator.clipboard.read(); })
                .then(function (items) {
                  log([items.length, items[0] instanceof ClipboardItem, items[0].types.join(',')].join('|'));
                  return Promise.all([items[0].getType('text/html'), navigator.clipboard.readText()]).then(function (r) {
                    return r[0].text().then(function (t) { log([t, r[0].type, r[1]].join('|')); return items[0]; });
                  });
                })
                .then(function (stale) {
                  return navigator.clipboard.writeText('newer').then(function () { return stale.getType('text/plain'); });
                })
                .then(null, function (e) { log('stale ' + e.name); });
              navigator.clipboard.write([new ClipboardItem({ 'text/csv': 'a,b' })]).then(null, function (e) { log('csv ' + e.name); });
              navigator.clipboard.write([new ClipboardItem({ 'text/plain': Promise.reject(1) })]).then(null, function (e) { log('rejected ' + e.name); });
              navigator.clipboard.write(['not an item']).then(null, function (e) { log('sequence ' + e.name); });
              navigator.clipboard.read({ unsanitized: ['text/html'] }).then(null, function (e) { log('unsanitized ' + e.name); });
            });
            """);
        Gesture(page);
        page.PumpUntilIdle();

        page.Log.Should().BeEquivalentTo(
            "sequence TypeError", "unsanitized NotAllowedError", "csv NotAllowedError", "rejected NotAllowedError",
            "1|true|text/plain,text/html", "<i>x</i>|text/html|x", "stale InvalidStateError");
    }

    private static void Gesture(SessionPage page)
    {
        page.Session.DispatchEvent(page.Document.DocumentElement!, new MouseEvent("mousedown"));
    }
}
