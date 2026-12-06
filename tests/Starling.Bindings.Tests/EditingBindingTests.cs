// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Script editing APIs: <c>execCommand</c>, <c>designMode</c>, <c>Selection.modify</c> and
/// <c>InputEvent.getTargetRanges</c>.</summary>
[TestClass]
public sealed class EditingBindingTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("editing", "https://w3c.github.io/editing/docs/execCommand/#the-inserttext-command", "8.21")]
    [Spec("input-events", "https://w3c.github.io/input-events/#event-type-input", "4.2")]
    public void InsertText_inserts_at_the_caret_and_fires_only_input()
    {
        Results("""
            document.body.innerHTML = '<div id=txt contenteditable></div>';
            var txt = document.getElementById('txt');
            var events = [];
            txt.addEventListener('beforeinput', e => events.push('beforeinput'));
            txt.addEventListener('input', e => events.push(e.type + ':' + e.inputType + ':' + e.data + ':' + e.isTrusted));
            txt.focus();
            out(document.execCommand('insertText', false, 'a'));
            out(document.execCommand('insertText', false, 'bc'));
            out(txt.innerHTML);
            out(events.join(' '));
            """).Should().Equal("true", "true", "abc", "input:insertText:a:true input:insertText:bc:true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#making-entire-documents-editable:-the-designmode-idl-attribute", "6.8.2")]
    public void DesignMode_turns_the_document_editable()
    {
        Results("""
            out(document.designMode);
            document.body.innerHTML = '<p id=p>x</p>';
            document.designMode = 'ON';
            out(document.designMode + ',' + document.getElementById('p').isContentEditable);
            document.designMode = 'bogus';
            out(document.designMode);
            document.designMode = 'off';
            out(document.designMode + ',' + document.getElementById('p').isContentEditable);
            """).Should().Equal("off", "on,true", "on", "off,false");
    }

    [SpecFact]
    [Spec("editing", "https://w3c.github.io/editing/docs/execCommand/#the-bold-command", "7.2")]
    [Spec("input-events", "https://w3c.github.io/input-events/#interface-InputEvent-Attributes", "3.1")]
    public void Format_commands_nest_and_fire_format_input_types()
    {
        Results("""
            document.body.innerHTML = '<div id=txt contenteditable>abc</div>';
            var txt = document.getElementById('txt');
            var events = [];
            txt.addEventListener('input', e => events.push(e.inputType + ':' + e.data));
            getSelection().setBaseAndExtent(txt.firstChild, 0, txt.firstChild, 3);
            out(document.execCommand('bold'));
            out(txt.innerHTML);
            document.execCommand('italic');
            document.execCommand('underline');
            out(txt.innerHTML);
            out(document.queryCommandState('bold') + ',' + document.queryCommandState('italic'));
            document.execCommand('bold');
            out(txt.innerHTML);
            out(events.join(' '));
            """).Should().Equal("true", "<b>abc</b>", "<b><i><u>abc</u></i></b>", "true,true", "<i><u>abc</u></i>",
            "formatBold:null formatItalic:null formatUnderline:null formatBold:null");
    }

    [SpecFact]
    [Spec("editing", "https://w3c.github.io/editing/docs/execCommand/#the-insertparagraph-command", "8.15")]
    public void Paragraph_line_break_and_delete_commands_edit_at_the_caret()
    {
        Results("""
            document.body.innerHTML = '<div id=txt contenteditable><p>abcd</p></div>';
            var txt = document.getElementById('txt');
            getSelection().collapse(txt.firstChild.firstChild, 2);
            document.execCommand('insertParagraph');
            out(txt.innerHTML);
            document.execCommand('insertLineBreak');
            out(txt.innerHTML);
            document.execCommand('delete');
            document.execCommand('delete');
            out(txt.innerHTML);
            document.execCommand('forwardDelete');
            out(txt.innerHTML);
            """).Should().Equal("<p>ab</p><p>cd</p>", "<p>ab</p><p><br>cd</p>", "<p>abcd</p>", "<p>abd</p>");
    }

    [SpecFact]
    [Spec("editing", "https://w3c.github.io/editing/docs/execCommand/#the-inserthtml-command", "8.12")]
    public void InsertHtml_replaces_the_selection_with_parsed_markup()
    {
        Results("""
            document.body.innerHTML = '<div id=txt contenteditable>a-c</div>';
            var txt = document.getElementById('txt');
            getSelection().setBaseAndExtent(txt.firstChild, 1, txt.firstChild, 2);
            out(document.execCommand('insertHTML', false, '<em>b</em>'));
            out(txt.innerHTML);
            """).Should().Equal("true", "a<em>b</em>c");
    }

    [SpecFact]
    [Spec("editing", "https://w3c.github.io/editing/docs/execCommand/#the-undo-command", "9")]
    public void Undo_and_redo_follow_the_real_history()
    {
        Results("""
            document.body.innerHTML = '<div id=txt contenteditable>a</div>';
            var txt = document.getElementById('txt');
            out(document.queryCommandEnabled('undo') + ',' + document.execCommand('undo'));
            getSelection().collapse(txt.firstChild, 1);
            document.execCommand('insertText', false, 'b');
            out(document.queryCommandEnabled('undo'));
            out(document.execCommand('undo') + ',' + txt.innerHTML);
            out(document.execCommand('redo') + ',' + txt.innerHTML);
            out(document.execCommand('redo'));
            """).Should().Equal("false,false", "true", "true,a", "true,ab", "false");
    }

    [SpecFact]
    [Spec("editing", "https://w3c.github.io/editing/docs/execCommand/#methods-to-query-and-execute-commands", "2")]
    public void Commands_outside_an_editing_host_are_disabled_and_unknown_ones_unsupported()
    {
        Results("""
            document.body.innerHTML = '<p id=p>abc</p>';
            var p = document.getElementById('p');
            getSelection().setBaseAndExtent(p.firstChild, 0, p.firstChild, 1);
            out(document.queryCommandSupported('bold') + ',' + document.queryCommandEnabled('bold'));
            out(document.execCommand('bold') + ',' + p.innerHTML);
            out(document.queryCommandSupported('fontSize') + ',' + document.execCommand('fontSize', false, '7'));
            out(document.execCommand('selectAll') + ',' + getSelection().toString());
            """).Should().Equal("true,false", "false,abc", "false,false", "true,abc");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#attr-contenteditable", "6.8.1")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-tabindex", "6.6.3")]
    public void ContentEditable_states_inherit_and_make_hosts_focusable()
    {
        Results("""
            document.body.innerHTML = '<div id=a contenteditable=PLAINTEXT-ONLY><span id=b>x</span><span id=c contenteditable=false>y</span></div><div id=d contenteditable=bogus></div>';
            var ids = ['a', 'b', 'c', 'd'];
            out(ids.map(id => document.getElementById(id).isContentEditable).join(','));
            out(document.getElementById('a').contentEditable);
            document.getElementById('a').focus();
            out(document.activeElement.id + ',' + document.getElementById('a').tabIndex);
            """).Should().Equal("true,true,false,false", "plaintext-only", "a,-1");
    }

    [SpecFact]
    [Spec("input-events", "https://w3c.github.io/input-events/#dom-inputevent-gettargetranges", "3.1")]
    public void InputEvent_carries_the_target_ranges_it_was_constructed_with()
    {
        Results("""
            document.body.innerHTML = '<p id=p>abc</p>';
            var text = document.getElementById('p').firstChild;
            var range = new StaticRange({ startContainer: text, startOffset: 1, endContainer: text, endOffset: 2 });
            var e = new InputEvent('beforeinput', { targetRanges: [range] });
            var ranges = e.getTargetRanges();
            out(ranges.length + ',' + (ranges[0] === range) + ',' + new InputEvent('input').getTargetRanges().length);
            """).Should().Equal("1,true,0");
    }

    [SpecFact]
    [Spec("selection-api", "https://w3c.github.io/selection-api/#dom-selection-modify", "3")]
    public void Modify_moves_and_extends_by_character_and_word()
    {
        Results("""
            document.body.innerHTML = '<div id=host contenteditable>one two</div>';
            var text = document.getElementById('host').firstChild;
            var s = getSelection();
            s.collapse(text, 0);
            s.modify('move', 'forward', 'character');
            out(s.focusOffset);
            s.modify('extend', 'forward', 'word');
            out(s.anchorOffset + ',' + s.focusOffset + ',' + s.toString());
            """).Should().Equal("1", "1,3,ne");
    }

    [SpecFact]
    [Spec("selection-api", "https://w3c.github.io/selection-api/#dom-selection-modify", "3")]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Grapheme_Cluster_Boundaries", "3")]
    public void Modify_by_character_steps_over_whole_grapheme_clusters()
    {
        Results("""
            document.body.innerHTML = '<div id=host contenteditable>\u0915\u094D\u0937\uD83D\uDC69\u200D\uD83D\uDC69\u200D\uD83D\uDC67\uD83C\uDDEF\uD83C\uDDF5</div>';
            var text = document.getElementById('host').firstChild;
            var s = getSelection();
            s.collapse(text, 0);
            s.modify('move', 'forward', 'character');
            out(s.focusOffset);
            s.modify('move', 'forward', 'character');
            out(s.focusOffset);
            s.modify('move', 'forward', 'character');
            out(s.focusOffset);
            s.modify('move', 'backward', 'character');
            out(s.focusOffset);
            """).Should().Equal("3", "11", "15", "11");
    }

    [SpecFact]
    [Spec("selection-api", "https://w3c.github.io/selection-api/#dom-selection-modify", "3")]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Word_Boundaries", "4")]
    public void Modify_moves_by_word_at_UAX_29_word_boundaries()
    {
        Results("""
            document.body.innerHTML = '<div id=host contenteditable><p>can\'t 3.14 x</p><p>next one</p></div>';
            var text = document.querySelector('#host p').firstChild;
            var s = getSelection();
            s.collapse(text, 0);
            s.modify('move', 'forward', 'word');
            out(s.focusOffset);
            s.modify('move', 'forward', 'word');
            out(s.focusOffset);
            s.modify('move', 'backward', 'word');
            out(s.focusOffset);
            s.collapse(text, 12);
            s.modify('move', 'forward', 'word');
            out(s.focusNode.data + ',' + s.focusOffset);
            s.modify('move', 'backward', 'word');
            s.modify('move', 'backward', 'word');
            out(s.focusNode.data + ',' + s.focusOffset);
            """).Should().Equal("5", "10", "6", "next one,4", "can't 3.14 x,11");
    }

    [SpecFact]
    [Spec("selection-api", "https://w3c.github.io/selection-api/#dom-selection-modify", "3")]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Sentence_Boundaries", "5")]
    public void Modify_moves_by_sentence_and_to_sentence_boundaries()
    {
        Results("""
            document.body.innerHTML = '<div id=host contenteditable>One etc. two. "Three four?" Five.</div><div id=next contenteditable><p>A b.</p><p>C d.</p></div>';
            var text = document.getElementById('host').firstChild;
            var s = getSelection();
            s.collapse(text, 0);
            s.modify('move', 'forward', 'sentence');
            out(s.focusOffset);
            s.modify('move', 'forward', 'sentence');
            out(s.focusOffset);
            s.modify('extend', 'backward', 'sentence');
            out(s.anchorOffset + ',' + s.focusOffset);
            s.collapse(text, 17);
            s.modify('move', 'forward', 'sentenceboundary');
            out(s.focusOffset);
            s.collapse(text, 17);
            s.modify('move', 'backward', 'sentenceboundary');
            out(s.focusOffset);
            var first = document.querySelector('#next p').firstChild;
            s.collapse(first, 4);
            s.modify('move', 'forward', 'sentence');
            out(s.focusNode.data + ',' + s.focusOffset);
            s.modify('move', 'backward', 'sentence');
            s.modify('move', 'backward', 'sentence');
            out(s.focusNode.data + ',' + s.focusOffset);
            """).Should().Equal("13", "27", "27,14", "27", "14", "C d.,4", "A b.,0");
    }
}
