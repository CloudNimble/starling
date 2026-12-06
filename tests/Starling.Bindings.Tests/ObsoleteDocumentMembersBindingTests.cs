// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §16.3.4 obsolete Document members, with <c>document.all</c>
/// as an <c>HTMLAllCollection</c>.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/obsolete.html#other-elements,-attributes-and-apis", "16.3.4")]
public sealed class ObsoleteDocumentMembersBindingTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-IsHTMLDDA-internal-slot", "B.3.6")]
    public void All_is_falsy_typeof_undefined_and_loosely_equal_to_null()
    {
        Results("""
            out(typeof document.all);
            out(!document.all);
            out(document.all == null && document.all == undefined && document.all !== undefined);
            out(document.all ?? 'nullish');
            out(document.all === document.all);
            out(Object.prototype.toString.call(document.all));
            out(document.all instanceof HTMLAllCollection);
            """).Should().Equal("undefined", "true", "true", "[object HTMLAllCollection]", "true", "[object HTMLAllCollection]", "true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/common-dom-interfaces.html#the-htmlallcollection-interface", "2.6.2.1")]
    public void All_lists_every_element_and_finds_them_by_index_id_and_name()
    {
        Results("""
            document.body.innerHTML = '<div id=x></div><img name=pic><span name=pic></span><input name=dup><p id=dup></p>';
            var all = document.all;
            out(all.length === document.getElementsByTagName('*').length);
            out(all[0] === document.documentElement && all.item(0) === all[0] && all.item('1') === document.head);
            out(all.x === document.getElementById('x') && all.namedItem('x') === all.x);
            out(all.pic.localName);
            out(all.namedItem('dup') instanceof HTMLCollection && all.namedItem('dup').length);
            out(all.item() + ',' + all.item(undefined) + ',' + all.namedItem('') + ',' + all.nothing + ',' + all[999]);
            out(Object.keys(all).indexOf('x') < 0 && Object.getOwnPropertyNames(all).indexOf('x') >= 0);
            out(Array.from(all).length === all.length);
            var before = all.length;
            document.body.appendChild(document.createElement('b'));
            out(all.length - before);
            """).Should().Equal("true", "true", "true", "img", "2", "null,null,null,undefined,undefined", "true", "true", "1");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/common-dom-interfaces.html#the-htmlallcollection-interface", "2.6.2.1")]
    public void A_repeated_read_site_sees_document_all_change()
    {
        var results = Results("""
            function named() { return document.all.probe; }
            function indexed() { return document.all[1]; }
            function size() { return document.all.length; }
            var seen = [];
            for (var i = 0; i < 50; i++) { named(); indexed(); size(); }
            seen.push(named() === undefined, size());
            var probe = document.createElement('p');
            probe.id = 'probe';
            document.body.appendChild(probe);
            for (var j = 0; j < 50; j++) { named(); }
            seen.push(named() === probe, size());
            probe.id = 'other';
            seen.push(named() === undefined, document.all.other === probe);
            var first = indexed();
            document.documentElement.insertBefore(document.createElement('meta'), document.head);
            seen.push(indexed() !== first);
            out(seen.join());
            """);

        results.Should().Equal("true,3,true,4,true,true,true");
    }

    [SpecFact]
    public void Applets_is_empty_and_the_event_capture_methods_do_nothing()
    {
        Results("""
            document.body.innerHTML = '<applet></applet><object></object>';
            out(document.applets instanceof HTMLCollection && document.applets.length);
            out(document.clear() + ',' + document.captureEvents() + ',' + document.releaseEvents());
            out(document.body.innerHTML);
            out(Document.prototype.clear.length + ',' + Document.prototype.captureEvents.length);
            """).Should().Equal("0", "undefined,undefined,undefined", "<applet></applet><object></object>", "0,0");
    }

    [SpecFact]
    [Spec("editing", "https://w3c.github.io/editing/docs/execCommand/#execcommand()", "execCommand")]
    public void Unsupported_commands_answer_false_and_leave_the_document_unchanged()
    {
        Results("""
            document.body.innerHTML = '<div contenteditable>text</div>';
            var html = document.body.innerHTML;
            out(document.execCommand('fontSize', false, '7') + ',' + document.execCommand('copy'));
            out(document.queryCommandSupported('fontSize') + ',' + document.queryCommandEnabled('copy'));
            out(document.queryCommandState('bold') + ',' + document.queryCommandIndeterm('bold') + ',' + JSON.stringify(document.queryCommandValue('fontSize')));
            out(document.body.innerHTML === html);
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            out(err(() => document.execCommand()) + ',' + Document.prototype.execCommand.length);
            """).Should().Equal("false,false", "false,false", "false,false,\"\"", "true", "TypeError,1");
    }
}
