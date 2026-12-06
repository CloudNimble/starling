// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.Events;
using Starling.Spec;

namespace Starling.Dom.Tests;

/// <summary>HTML focus across shadow trees: retargeted activeElement and focus events, delegatesFocus, and
/// sequential navigation through focus navigation scopes.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#focus", "6.6")]
public sealed class ShadowFocusTests
{
    private static readonly ShadowRootInit Open = new()
    {
        Mode = ShadowRootMode.Open,
        DelegatesFocus = false,
        SlotAssignment = SlotAssignmentMode.Named,
        Clonable = false,
        Serializable = false,
    };

    private static readonly Action<EventTarget, Event> Direct = static (target, evt) => target.DispatchEvent(evt);

    private static (Document Doc, Element Body) Page()
    {
        var doc = new Document();
        var html = (Element)doc.AppendChild(doc.CreateElement("html"));
        var body = (Element)html.AppendChild(doc.CreateElement("body"));
        return (doc, body);
    }

    private static Element Add(Node parent, string name, string? id = null)
    {
        var document = parent as Document ?? parent.OwnerDocument!;
        var element = (Element)parent.AppendChild(document.CreateElement(name));
        if (id is not null)
        {
            element.Id = id;
        }

        return element;
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-documentorshadowroot-activeelement", "6.6.4")]
    public void ActiveElement_is_retargeted_to_each_tree()
    {
        var (doc, body) = Page();
        var host = Add(body, "div");
        var root = host.AttachShadow(Open);
        var innerHost = Add(root, "div");
        var innerRoot = innerHost.AttachShadow(Open with { Mode = ShadowRootMode.Closed });
        var button = Add(innerRoot, "button");

        HtmlFocus.FocusFromScript(button, default);

        doc.ActiveElement.Should().BeSameAs(host);
        root.ActiveElement.Should().BeSameAs(innerHost);
        innerRoot.ActiveElement.Should().BeSameAs(button);
    }

    [SpecFact]
    [Spec("ui-events", "https://w3c.github.io/uievents/#event-type-focusin")]
    public void Focus_events_are_retargeted_and_a_move_inside_one_tree_stays_inside_it()
    {
        var (doc, body) = Page();
        var outside = Add(body, "button", "out");
        var host = Add(body, "div", "host");
        var root = host.AttachShadow(Open);
        var first = Add(root, "button", "first");
        var second = Add(root, "button", "second");
        var log = new List<string>();
        static string Id(EventTarget? target) => (target as Element)?.Id ?? "null";
        foreach (var type in new[] { "focusin", "focusout" })
        {
            doc.AddEventListener(type, e => log.Add($"doc {type} {Id(e.Target)} {Id(((FocusEvent)e).RelatedTarget)}"));
            root.AddEventListener(type, e => log.Add($"root {type} {Id(e.Target)} {Id(((FocusEvent)e).RelatedTarget)}"));
        }

        host.AddEventListener("focus", e => log.Add($"host focus {Id(e.Target)}"));
        HtmlFocus.FocusFromScript(outside, default);
        log.Clear();

        HtmlFocus.FocusFromScript(first, default);
        log.Should().Equal("doc focusout out host", "host focus host", "root focusin first out", "doc focusin host out");

        log.Clear();
        HtmlFocus.FocusFromScript(second, default);
        log.Should().Equal("root focusout first second", "root focusin second first");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#focus-delegate", "6.6.3")]
    public void Focusing_a_host_that_delegates_focus_focuses_its_delegate_or_keeps_focus_inside()
    {
        var (doc, body) = Page();
        var host = Add(body, "div");
        host.SetAttribute("tabindex", "0");
        var root = host.AttachShadow(Open with { DelegatesFocus = true });
        Add(root, "span");
        var first = Add(root, "input");
        var second = Add(root, "button");

        HtmlFocus.IsFocusable(host).Should().BeFalse();
        host.Focus(default);
        doc.FocusedElement.Should().BeSameAs(first);

        HtmlFocus.FocusFromScript(second, default);
        host.Focus(default);
        doc.FocusedElement.Should().BeSameAs(second);

        second.SetAttribute("autofocus", "");
        HtmlFocus.FocusViewport(doc, Direct);
        host.Focus(default);
        doc.FocusedElement.Should().BeSameAs(second);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#focus-delegate", "6.6.3")]
    public void A_press_inside_a_host_that_delegates_focus_focuses_its_delegate()
    {
        var (doc, body) = Page();
        var host = Add(body, "div");
        var root = host.AttachShadow(Open with { DelegatesFocus = true });
        var label = Add(root, "span");
        var field = Add(root, "input");

        HtmlFocus.FocusFromPointer(doc, label, Direct);

        doc.FocusedElement.Should().BeSameAs(field);
    }

    [SpecFact]
    public void A_press_on_slotted_content_focuses_the_focusable_slot_ancestor_in_the_shadow_tree()
    {
        var (doc, body) = Page();
        var host = Add(body, "div");
        var root = host.AttachShadow(Open);
        var button = Add(root, "button");
        Add(button, "slot");
        var light = Add(host, "span");

        HtmlFocus.FocusFromPointer(doc, light, Direct);

        doc.FocusedElement.Should().BeSameAs(button);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#flattened-tabindex-ordered-focus-navigation-scope", "6.6.3")]
    public void Tab_walks_into_shadow_trees_and_slots_in_flat_order()
    {
        var (doc, body) = Page();
        Add(body, "button", "a");
        var host = Add(body, "div", "host");
        var root = host.AttachShadow(Open);
        Add(root, "button", "b1");
        Add(root, "slot");
        Add(root, "button", "b2");
        Add(host, "button", "light");
        var skipped = Add(body, "div", "skipped");
        skipped.SetAttribute("tabindex", "-1");
        Add(skipped.AttachShadow(Open), "button", "hidden");
        var delegating = Add(body, "div", "delegating");
        delegating.SetAttribute("tabindex", "0");
        Add(delegating.AttachShadow(Open with { DelegatesFocus = true }), "button", "d");
        Add(body, "button", "c");

        var order = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            HtmlFocus.NavigateSequentially(doc, backward: false, Direct);
            order.Add(doc.FocusedElement?.Id ?? "none");
        }

        order.Should().Equal("a", "b1", "light", "b2", "d", "c", "a");

        HtmlFocus.NavigateSequentially(doc, backward: true, Direct);
        doc.FocusedElement!.Id.Should().Be("c");
        HtmlFocus.NavigateSequentially(doc, backward: true, Direct);
        doc.FocusedElement!.Id.Should().Be("d");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#flush-autofocus-candidates", "6.6.6")]
    public void Autofocus_inside_a_shadow_tree_takes_focus()
    {
        var (doc, body) = Page();
        var host = Add(body, "div");
        var field = Add(host.AttachShadow(Open), "input");
        field.SetAttribute("autofocus", "");

        HtmlFocus.RunAutofocus(doc);

        doc.FocusedElement.Should().BeSameAs(field);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interactive-elements.html#dialog-focusing-steps", "4.11.4")]
    public void A_modal_dialog_focuses_into_a_host_that_delegates_focus()
    {
        var (doc, body) = Page();
        var dialog = Add(body, "dialog");
        var host = Add(dialog, "div");
        var field = Add(host.AttachShadow(Open with { DelegatesFocus = true }), "input");

        HtmlDialog.ShowModal(dialog);

        doc.FocusedElement.Should().BeSameAs(field);
    }
}
