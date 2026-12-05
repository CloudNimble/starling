// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>FileReader from page script: event order, results and state errors.</summary>
[TestClass]
public sealed class FileReaderTests
{
    private const string FileApi = "https://w3c.github.io/FileAPI/";
    private const string ReadOperation = "6.3 The read operation";

    private const string LogEvents = """
        function watch(reader, name) {
          ['loadstart', 'progress', 'load', 'abort', 'error', 'loadend'].forEach(function (type) {
            reader.addEventListener(type, function (e) {
              log([name, type, e instanceof ProgressEvent, e.isTrusted, e.loaded, e.total, reader.readyState].join('|'));
            });
          });
        }
        """;

    [SpecFact]
    [Spec("FileAPI", FileApi + "#readOperation", ReadOperation)]
    public void A_read_fires_its_events_as_tasks_in_order_and_sets_the_result()
    {
        using var page = new SessionPage();
        page.Run(LogEvents + """
            var reader = new FileReader();
            watch(reader, 'r');
            log(['start', reader.readyState, reader.result, reader.error, FileReader.LOADING].join('|'));
            reader.readAsText(new Blob(['hé']));
            log(['sync', reader.readyState, reader.result].join('|'));
            reader.onload = function () { log('result ' + reader.result); };
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal(
            "start|0|||1",
            "sync|1|",
            "r|loadstart|true|true|0|3|1",
            "r|progress|true|true|3|3|1",
            "r|load|true|true|3|3|2",
            "result hé",
            "r|loadend|true|true|3|3|2");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#readOperation", ReadOperation)]
    public void An_empty_blob_fires_no_progress()
    {
        using var page = new SessionPage();
        page.Run(LogEvents + """
            var reader = new FileReader();
            watch(reader, 'r');
            reader.readAsDataURL(new Blob([]));
            reader.onloadend = function () { log(reader.result.replace(';', ' ')); };
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("r|loadstart|true|true|0|0|1", "r|load|true|true|0|0|2", "r|loadend|true|true|0|0|2", "data:application/octet-stream base64,");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#dfn-readAsText", "6.2.3 The readAsText() method")]
    public void ReadAsText_uses_the_BOM_then_the_label_and_ArrayBuffer_results_keep_their_identity()
    {
        using var page = new SessionPage();
        page.Run("""
            var a = new FileReader(), b = new FileReader(), c = new FileReader();
            a.onload = function () { log('bom ' + a.result); };
            a.readAsText(new Blob([new Uint8Array([0xFF, 0xFE, 0x41, 0x00])]), 'windows-1252');
            b.onload = function () { log('label ' + b.result); };
            b.readAsText(new Blob([new Uint8Array([0xE9])]), 'latin1');
            c.onload = function () {
              log(['buffer', c.result instanceof ArrayBuffer, c.result.byteLength, c.result === c.result].join('|'));
            };
            c.readAsArrayBuffer(new Blob(['abc']));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("bom A", "label é", "buffer|true|3|true");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#readOperation", ReadOperation)]
    public void A_second_read_while_loading_throws_InvalidStateError()
    {
        using var page = new SessionPage();
        page.Run("""
            var reader = new FileReader();
            reader.readAsArrayBuffer(new Blob(['x']));
            try { reader.readAsText(new Blob(['y'])); } catch (e) { log(e.name + ' ' + (e instanceof DOMException)); }
            reader.onload = function () { log('loaded ' + reader.result.byteLength); };
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("InvalidStateError true", "loaded 1");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#dfn-abort", "6.2.6 The abort() method")]
    public void Abort_fires_abort_and_loadend_at_once_and_drops_the_queued_events()
    {
        using var page = new SessionPage();
        page.Run(LogEvents + """
            var reader = new FileReader();
            watch(reader, 'r');
            reader.abort();
            log('idle abort ' + reader.readyState);
            reader.readAsText(new Blob(['abc']));
            reader.abort();
            log(['after', reader.readyState, reader.result].join('|'));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("idle abort 0", "r|abort|true|true|0|3|2", "r|loadend|true|true|0|3|2", "after|2|");
    }

    [SpecFact]
    [Spec("FileAPI", FileApi + "#readOperation", ReadOperation)]
    public void A_read_started_from_onload_suppresses_loadend_of_the_first()
    {
        using var page = new SessionPage();
        page.Run("""
            var reader = new FileReader(), reads = 0;
            reader.onload = function () {
              log('load ' + reader.result);
              if (reads++ === 0) { reader.readAsText(new Blob(['second'])); }
            };
            reader.onloadend = function () { log('loadend ' + reader.result); };
            reader.readAsText(new Blob(['first']));
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("load first", "load second", "loadend second");
    }
}
