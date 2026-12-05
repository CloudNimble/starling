// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Blob reads, blob URLs and FileList, from page script.</summary>
[TestClass]
public sealed class FileApiTests
{
    private const string FileApi = "https://w3c.github.io/FileAPI/";

    [SpecFact]
    [Spec("FileAPI", FileApi + "#dom-blob-bytes", "3.3.6 The bytes() method")]
    public void Bytes_text_and_arrayBuffer_read_the_blob()
    {
        using var page = new SessionPage();
        page.Run("""
            var blob = new Blob([new Uint8Array([0xEF, 0xBB, 0xBF]), 'hé']);
            blob.bytes().then(function (b) { log(['bytes', b instanceof Uint8Array, b.length, b[3]].join('|')); });
            blob.text().then(function (t) { log(['text', t.length, t].join('|')); });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("bytes|true|6|104", "text|2|hé");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#dom-blob-stream", "3.3.3 The stream() method")]
    public void Stream_yields_the_bytes_then_closes()
    {
        using var page = new SessionPage();
        page.Run("""
            var big = new Uint8Array(70000);
            big[69999] = 7;
            var reader = new Blob(['ab', big]).stream().getReader();
            var total = 0, chunks = 0, last = -1;
            function pump() {
              return reader.read().then(function (r) {
                if (r.done) { log([chunks > 1, total, last].join('|')); return; }
                chunks++; total += r.value.length; last = r.value[r.value.length - 1];
                log(r.value instanceof Uint8Array);
                return pump();
              });
            }
            pump();
            new Blob([]).stream().getReader().read().then(function (r) { log('empty ' + r.done); });
            """);
        page.PumpUntilIdle();

        page.Log.Should().Contain("empty true").And.Contain("true|70002|7");
        page.Log.Where(entry => entry == "true").Should().HaveCountGreaterThan(1);
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#dfn-createObjectURL", "8.3.1 createObjectURL")]
    public async Task CreateObjectURL_gives_a_blob_URL_of_the_page_origin_that_fetch_reads()
    {
        using var page = new SessionPage();
        page.Run("""
            var url = URL.createObjectURL(new Blob(['payload'], { type: 'text/plain' }));
            log(/^blob:https:\/\/example\.test\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(url));
            fetch(url + '#fragment').then(function (r) {
              log([r.status, r.headers.get('content-type'), r.headers.get('content-length')].join('|'));
              return r.text();
            }).then(function (t) { log(t); });
            """);
        await page.PumpUntilLogged(3);

        page.Log.Should().Equal("true", "200|text/plain|7", "payload");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#dfn-revokeObjectURL", "8.3.2 revokeObjectURL")]
    public async Task A_revoked_URL_fails_to_fetch_but_a_fetch_started_before_the_revoke_succeeds()
    {
        using var page = new SessionPage();
        page.Run("""
            var early = URL.createObjectURL(new Blob(['early']));
            fetch(early).then(function (r) { return r.text(); }).then(function (t) { log('early ' + t); });
            URL.revokeObjectURL(early);
            var late = URL.createObjectURL(new Blob(['late']));
            URL.revokeObjectURL(late);
            fetch(late).then(function () { log('late fetched'); }, function (e) { log('late ' + e.name); });
            fetch(URL.createObjectURL(new Blob(['x'])), { method: 'POST', body: 'y' })
              .then(function () { log('post fetched'); }, function (e) { log('post ' + e.name); });
            URL.revokeObjectURL('not a url');
            URL.revokeObjectURL('https://example.test/');
            """);
        await page.PumpUntilLogged(3);

        page.Log.Should().BeEquivalentTo("early early", "late TypeError", "post TypeError");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#dfn-createObjectURL", "8.3.1 createObjectURL")]
    public void CreateObjectURL_rejects_a_value_that_is_not_a_blob()
    {
        using var page = new SessionPage();
        page.Run("""
            try { URL.createObjectURL('text'); } catch (e) { log(e.name); }
            try { URL.createObjectURL(); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("TypeError", "TypeError");
    }

    [SpecFact]
    [Spec("xhr", "https://xhr.spec.whatwg.org/#the-send()-method", "3.5.6 The send() method")]
    public async Task XMLHttpRequest_reads_a_blob_URL()
    {
        using var page = new SessionPage();
        page.Run("""
            var xhr = new XMLHttpRequest();
            xhr.open('GET', URL.createObjectURL(new File(['from file'], 'a.txt', { type: 'text/plain' })));
            xhr.onload = function () { log([xhr.status, xhr.responseText, xhr.getResponseHeader('content-type')].join('|')); };
            xhr.onerror = function () { log('error'); };
            xhr.send();
            """);
        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("200|from file|text/plain");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#filelist-section", "5 The FileList Interface")]
    public void FileList_is_indexed_and_iterable_and_cannot_be_constructed()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            var a = new File(['a'], 'a.txt'), b = new File(['b'], 'b.txt');
            dt.items.add(a); dt.items.add(b);
            var files = dt.files;
            var names = [];
            for (var f of files) { names.push(f.name); }
            log([files instanceof FileList, files.length, files.item(0) === a, files[1] === b, files.item(2), files[2], names.join(',')].join('|'));
            try { new FileList(); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("true|2|true|true|||a.txt,b.txt", "TypeError");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#dom-input-files", "4.10.5.4 Common input element APIs")]
    public void A_file_input_keeps_its_FileList_until_script_assigns_another()
    {
        using var page = new SessionPage();
        page.Run("""
            var input = document.createElement('input');
            log('text ' + input.files);
            input.type = 'FILE';
            var empty = input.files;
            var dt = new DataTransfer();
            dt.items.add(new File(['x'], 'x.txt'));
            input.files = null;
            log([empty instanceof FileList, empty.length, input.files === empty].join('|'));
            input.files = dt.files;
            log([input.files === dt.files, input.files[0].name, 'files' in document.createElement('div')].join('|'));
            try { input.files = {}; } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("text null", "true|0|true", "true|x.txt|false", "TypeError");
    }
}
