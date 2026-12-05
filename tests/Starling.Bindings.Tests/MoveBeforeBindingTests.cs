// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>DOM §4.2.6 <c>moveBefore()</c> on the ParentNode mixin.</summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#dom-parentnode-movebefore", "4.2.6")]
public sealed class MoveBeforeBindingTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n"
            + "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    public void MoveBefore_moves_a_connected_node_and_keeps_its_identity()
    {
        Results("""
            var a = document.body.appendChild(document.createElement('div'));
            var b = document.body.appendChild(document.createElement('div'));
            var x = a.appendChild(document.createElement('span'));
            var t = a.appendChild(document.createTextNode('t'));
            b.moveBefore(x, null);
            out(a.childNodes.length + ',' + b.firstChild === x);
            b.moveBefore(t, x);
            out(b.firstChild === t && t.nextSibling === x);
            b.moveBefore(x, x);
            out(b.lastChild === x);
            out(['Element', 'Document', 'DocumentFragment'].map(n => typeof window[n].prototype.moveBefore).join());
            out(['Node', 'CharacterData', 'DocumentType', 'Text'].map(n => window[n].prototype.hasOwnProperty('moveBefore') || 'moveBefore' in window[n].prototype).join());
            out(Element.prototype.moveBefore.length);
            """).Should().Equal("false", "true", "true", "function,function,function", "false,false,false,false", "2");
    }

    [SpecFact]
    public void MoveBefore_rejects_moves_across_trees_and_invalid_nodes()
    {
        Results("""
            var connected = document.body.appendChild(document.createElement('div'));
            var detached = document.createElement('div');
            var child = connected.appendChild(document.createElement('p'));
            out(err(() => detached.moveBefore(child, null)));
            out(err(() => child.moveBefore(connected, null)));
            out(err(() => connected.moveBefore(connected, null)));
            out(err(() => connected.moveBefore(document.body.appendChild(document.createElement('i')), detached)));
            var frag = document.createDocumentFragment();
            var inner = frag.appendChild(document.createElement('b'));
            var other = frag.appendChild(document.createElement('u'));
            frag.moveBefore(other, inner);
            out(frag.firstChild === other);
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open' });
            var light = document.body.appendChild(document.createElement('em'));
            root.moveBefore(light, null);
            out(root.firstChild === light);
            out(err(() => document.moveBefore(document.createTextNode('x'), null)));
            out(err(() => document.moveBefore(connected, null)));
            out(err(() => connected.moveBefore(document.doctype || document.createElement('hr'), null)));
            out(err(() => connected.moveBefore({}, null)));
            out(err(() => connected.moveBefore(child)));
            """).Should().Equal(
                "HierarchyRequestError", "HierarchyRequestError", "HierarchyRequestError", "NotFoundError",
                "true", "true", "HierarchyRequestError", "HierarchyRequestError", "HierarchyRequestError",
                "TypeError", "TypeError");
    }

    [SpecFact]
    public void MoveBefore_queues_a_removal_and_an_insertion_record()
    {
        Results("""
            var a = document.body.appendChild(document.createElement('div'));
            var b = document.body.appendChild(document.createElement('div'));
            var x = a.appendChild(document.createElement('span'));
            var mo = new MutationObserver(() => {});
            mo.observe(document.body, { childList: true, subtree: true });
            b.moveBefore(x, null);
            var records = mo.takeRecords();
            out(records.length);
            out(records[0].target === a && records[0].removedNodes[0] === x && records[0].addedNodes.length === 0);
            out(records[1].target === b && records[1].addedNodes[0] === x && records[1].removedNodes.length === 0);
            """).Should().Equal("2", "true", "true");
    }

    [SpecFact]
    public void MoveBefore_keeps_focus_and_updates_live_ranges()
    {
        Results("""
            var a = document.body.appendChild(document.createElement('div'));
            var b = document.body.appendChild(document.createElement('div'));
            var input = a.appendChild(document.createElement('input'));
            var blurred = 0;
            input.addEventListener('blur', () => blurred++);
            input.focus();
            b.moveBefore(input, null);
            out(document.activeElement === input);
            out(blurred);
            var text = a.appendChild(document.createTextNode('abc'));
            var range = new Range();
            range.setStart(text, 1);
            range.setEnd(text, 2);
            b.moveBefore(text, null);
            out(range.startContainer === a && range.collapsed);
            """).Should().Equal("true", "0", "true");
    }

    [SpecFact]
    public void MoveBefore_runs_connectedMoveCallback_or_falls_back_to_disconnect_and_connect()
    {
        Results("""
            var calls = [];
            customElements.define('x-mover', class extends HTMLElement {
              connectedCallback() { calls.push('c'); }
              disconnectedCallback() { calls.push('d'); }
              connectedMoveCallback() { calls.push('m'); }
            });
            customElements.define('x-plain', class extends HTMLElement {
              connectedCallback() { calls.push('pc'); }
              disconnectedCallback() { calls.push('pd'); }
            });
            var a = document.body.appendChild(document.createElement('div'));
            var b = document.body.appendChild(document.createElement('div'));
            var mover = a.appendChild(document.createElement('x-mover'));
            var plain = a.appendChild(document.createElement('x-plain'));
            calls.length = 0;
            b.moveBefore(mover, null);
            b.moveBefore(plain, null);
            out(calls.join());
            """).Should().Equal("m,pd,pc");
    }

    [SpecFact]
    public void MoveBefore_across_a_shadow_boundary_updates_id_lookups()
    {
        Results("""
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open' });
            var target = document.body.appendChild(document.createElement('p'));
            target.id = 'moved';
            root.moveBefore(target, null);
            out((document.getElementById('moved') === null) + ',' + (root.getElementById('moved') === target));
            document.body.moveBefore(target, null);
            out((document.getElementById('moved') === target) + ',' + (root.getElementById('moved') === null));
            """).Should().Equal("true,true", "true,true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/popover.html#the-popover-attribute", "6.12")]
    public void MoveBefore_keeps_an_open_popover_and_a_modal_dialog_open()
    {
        Results("""
            var a = document.body.appendChild(document.createElement('div'));
            var b = document.body.appendChild(document.createElement('div'));
            var pop = a.appendChild(document.createElement('div'));
            pop.popover = 'manual';
            var dialog = a.appendChild(document.createElement('dialog'));
            var events = [];
            pop.addEventListener('beforetoggle', e => events.push(e.newState));
            dialog.addEventListener('close', () => events.push('close'));
            pop.showPopover();
            dialog.showModal();
            events.length = 0;
            b.moveBefore(pop, null);
            b.moveBefore(dialog, null);
            out([pop.matches(':popover-open'), dialog.open, dialog.matches(':modal'), events.join('/')].join());
            dialog.remove();
            pop.remove();
            out([pop.matches(':popover-open'), dialog.matches(':modal')].join());
            """).Should().Equal("true,true,true,", "false,false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/custom-elements.html#form-associated-custom-elements", "4.13.7")]
    public void MoveBefore_reports_a_new_form_owner_once_and_keeps_an_unchanged_one()
    {
        Results("""
            var calls = [];
            customElements.define('x-field', class extends HTMLElement {
              static formAssociated = true;
              formAssociatedCallback(form) { calls.push(form ? form.id : 'null'); }
              connectedMoveCallback() { calls.push('move'); }
            });
            var f1 = document.body.appendChild(document.createElement('form'));
            f1.id = 'f1';
            var f2 = document.body.appendChild(document.createElement('form'));
            f2.id = 'f2';
            var inner = f1.appendChild(document.createElement('div'));
            var field = f1.appendChild(document.createElement('x-field'));
            calls.length = 0;
            inner.moveBefore(field, null);
            out(calls.join());
            calls.length = 0;
            f2.moveBefore(field, null);
            out(calls.join() + ',' + (field.parentNode === f2));
            """).Should().Equal("move", "f2,move,true");
    }
}
