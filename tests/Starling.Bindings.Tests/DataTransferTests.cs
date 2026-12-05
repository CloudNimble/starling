// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The drag data model of script-created <c>DataTransfer</c> objects.</summary>
[TestClass]
public sealed class DataTransferTests
{
    private const string Dnd = "https://html.spec.whatwg.org/multipage/dnd.html";
    private const string DataTransferSection = "6.11.3 The DataTransfer interface";
    private const string ItemListSection = "6.11.3.1 The DataTransferItemList interface";
    private const string ItemSection = "6.11.3.2 The DataTransferItem interface";

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransfer", DataTransferSection)]
    public void A_new_DataTransfer_is_empty_with_effects_none()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            log([dt.dropEffect, dt.effectAllowed, dt.items.length, dt.types.length, Object.isFrozen(dt.types), dt.files.length,
                 dt.items === dt.items, dt.files === dt.files].join('|'));
            try { DataTransfer(); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("none|none|0|0|true|0|true|true", "TypeError");
    }

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransfer-setdata", DataTransferSection)]
    public void SetData_and_getData_normalize_text_and_url_formats()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            dt.setData('Text', 'plain');
            dt.setData('URL', '#comment\r\nhttps://a.test/\r\nhttps://b.test/');
            dt.setData('Custom/Type', 'x');
            log([dt.types.join(','), dt.getData('text/plain'), dt.getData('TEXT'), dt.getData('url'),
                 dt.getData('text/uri-list').split('\r\n').length, dt.getData('missing')].join('|'));
            dt.setData('text/plain', 'replaced');
            log([dt.types.join(','), dt.getData('text'), dt.items.length].join('|'));
            """);

        page.Log.Should().Equal(
            "text/plain,text/uri-list,custom/type|plain|plain|https://a.test/|3|",
            "text/uri-list,custom/type,text/plain|replaced|3");
    }

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransfer-cleardata", DataTransferSection)]
    public void ClearData_removes_strings_and_keeps_files()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            dt.setData('text/plain', 'a');
            dt.setData('text/html', '<b>');
            dt.items.add(new File(['f'], 'f.txt'));
            dt.clearData('TEXT');
            log(dt.types.join(','));
            dt.clearData();
            log([dt.types.join(','), dt.files.length, dt.items.length].join('|'));
            """);

        page.Log.Should().Equal("text/html,Files", "Files|1|1");
    }

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransfer-types", DataTransferSection)]
    public void Types_is_the_same_frozen_array_until_the_items_change()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            dt.setData('text/plain', 'a');
            var first = dt.types;
            log([first === dt.types, Object.isFrozen(first)].join('|'));
            dt.setData('text/html', 'b');
            log([first === dt.types, first.length, dt.types.length].join('|'));
            """);

        page.Log.Should().Equal("true|true", "false|1|2");
    }

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransfer-dropeffect", DataTransferSection)]
    public void DropEffect_and_effectAllowed_ignore_values_outside_their_lists()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            dt.dropEffect = 'copy'; dt.dropEffect = 'copyMove'; dt.dropEffect = 'COPY';
            dt.effectAllowed = 'linkMove'; dt.effectAllowed = 'bogus';
            log([dt.dropEffect, dt.effectAllowed].join('|'));
            """);

        page.Log.Should().Equal("copy|linkMove");
    }

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransferitemlist-add", ItemListSection)]
    public void Items_add_remove_and_clear_follow_the_list_rules()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            var item = dt.items.add('hello', 'TEXT/Plain');
            log([item instanceof DataTransferItem, item.kind, item.type, dt.items[0] === item, dt.items[1]].join('|'));
            try { dt.items.add('again', 'text/plain'); } catch (e) { log(e.name); }
            var file = dt.items.add(new File(['x'], 'x.png', { type: 'IMAGE/PNG' }));
            log([file.kind, file.type, file.getAsFile().name, item.getAsFile(), dt.types.join(',')].join('|'));
            try { dt.items.add('only one'); } catch (e) { log(e.name); }
            dt.items.remove(9);
            dt.items.remove(0);
            log([dt.items.length, item.kind === '', item.type === '', dt.items[0] === file].join('|'));
            dt.items.clear();
            log([dt.items.length, dt.files.length, file.kind === '', file.getAsFile()].join('|'));
            """);

        page.Log.Should().Equal(
            "true|string|text/plain|true|",
            "NotSupportedError",
            "file|image/png|x.png||text/plain,Files",
            "TypeError",
            "1|true|true|true",
            "0|0|true|");
    }

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransferitem-getasstring", ItemSection)]
    public void GetAsString_calls_back_in_a_task_for_string_items_only()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            dt.items.add('payload', 'text/plain');
            dt.items.add(new File(['f'], 'f.txt'));
            dt.items[0].getAsString(function (s) { log('string ' + s); });
            dt.items[1].getAsString(function () { log('file called'); });
            dt.items[0].getAsString(null);
            try { dt.items[0].getAsString({}); } catch (e) { log(e.name); }
            Promise.resolve().then(function () { log('microtask'); });
            log('sync');
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("TypeError", "sync", "microtask", "string payload");
    }

    [SpecFact]
    [Spec("html", Dnd + "#dom-datatransfer-setdragimage", DataTransferSection)]
    public void SetDragImage_takes_an_element()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            log(dt.setDragImage(document.body, 3, 4));
            try { dt.setDragImage({}, 0, 0); } catch (e) { log(e.name); }
            """);

        page.Log.Should().Equal("undefined", "TypeError");
    }

    [SpecFact]
    [Spec("html", Dnd + "#the-datatransferitemlist-interface", ItemListSection)]
    public void The_item_list_is_iterable_and_its_indices_are_read_only()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            dt.setData('a/b', '1'); dt.setData('c/d', '2');
            var types = [];
            for (var item of dt.items) { types.push(item.type); }
            dt.items[0] = null;
            log([types.join(','), Object.keys(dt.items).join(','), dt.items[0].type].join('|'));
            """);

        page.Log.Should().Equal("a/b,c/d|0,1|a/b");
    }

    [SpecFact]
    [Spec("html", Dnd + "#the-dragevent-interface", "6.11.4 The DragEvent interface")]
    public void DragEvent_is_a_MouseEvent_that_carries_its_DataTransfer()
    {
        using var page = new SessionPage();
        page.Run("""
            var dt = new DataTransfer();
            dt.setData('text', 'x');
            var e = new DragEvent('drop', { bubbles: true, clientX: 4, shiftKey: true, dataTransfer: dt });
            log([e instanceof MouseEvent, e.type, e.bubbles, e.clientX, e.shiftKey, e.dataTransfer === dt,
                 e.dataTransfer.getData('text/plain'), new DragEvent('dragstart').dataTransfer].join('|'));
            try { new DragEvent('x', { dataTransfer: {} }); } catch (err) { log(err.name); }
            """);

        page.Log.Should().Equal("true|drop|true|4|true|true|x|", "TypeError");
    }
}
