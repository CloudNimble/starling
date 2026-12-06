// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.Events;
using Starling.Spec;

namespace Starling.Dom.Tests;

/// <summary>DOM §2.9 dispatch across shadow trees: get the parent, retargeting of target, relatedTarget and touch
/// targets, composed, composedPath() with closed roots, and activation through the path.</summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#concept-event-dispatch", "2.9")]
public sealed class ShadowEventPathTests
{
    private static readonly ShadowRootInit Open = new()
    {
        Mode = ShadowRootMode.Open,
        DelegatesFocus = false,
        SlotAssignment = SlotAssignmentMode.Named,
        Clonable = false,
        Serializable = false,
    };

    private static readonly ShadowRootInit Closed = Open with { Mode = ShadowRootMode.Closed };

    private sealed record Tree(Document Doc, Element Html, Element Body, Element Host, ShadowRoot Root, Element Inner);

    private static Tree Build(ShadowRootInit init)
    {
        var doc = new Document();
        var html = (Element)doc.AppendChild(doc.CreateElement("html"));
        var body = (Element)html.AppendChild(doc.CreateElement("body"));
        var host = (Element)body.AppendChild(doc.CreateElement("div"));
        var root = host.AttachShadow(init);
        var inner = (Element)root.AppendChild(doc.CreateElement("span"));
        return new Tree(doc, html, body, host, root, inner);
    }

    private sealed record Seen(string At, EventTarget? Target, EventPhase Phase, IReadOnlyList<EventTarget> Path);

    private static List<Seen> Record(string type, params (string Name, EventTarget Target)[] targets)
    {
        var log = new List<Seen>();
        foreach (var (name, target) in targets)
        {
            target.AddEventListener(type, e => log.Add(new Seen(name, e.Target, e.EventPhase, e.ComposedPath)));
        }

        return log;
    }

    [SpecFact]
    public void A_composed_event_from_an_open_shadow_tree_reaches_the_document_retargeted_to_the_host()
    {
        var t = Build(Open);
        var log = Record("ping", ("inner", t.Inner), ("root", t.Root), ("host", t.Host), ("doc", t.Doc));

        var @event = new Event("ping", new EventInit(Bubbles: true, Composed: true));
        t.Inner.DispatchEvent(@event);

        log.Select(s => s.At).Should().Equal("inner", "root", "host", "doc");
        log.Select(s => s.Target).Should().Equal(t.Inner, t.Inner, t.Host, t.Host);
        log.Select(s => s.Phase).Should().Equal(EventPhase.AtTarget, EventPhase.BubblingPhase, EventPhase.AtTarget,
            EventPhase.BubblingPhase);
        EventTarget[] full = [t.Inner, t.Root, t.Host, t.Body, t.Html, t.Doc];
        log.Should().AllSatisfy(s => s.Path.Should().Equal(full));
        @event.Target.Should().BeSameAs(t.Host, "the target after dispatch is the one seen outside every shadow tree");
        @event.ComposedPath.Should().BeEmpty();
    }

    [SpecFact]
    public void A_non_composed_event_stops_at_the_shadow_root()
    {
        var t = Build(Open);
        var log = Record("ping", ("inner", t.Inner), ("root", t.Root), ("host", t.Host), ("doc", t.Doc));

        var @event = new Event("ping", new EventInit(Bubbles: true));
        t.Inner.DispatchEvent(@event);

        log.Select(s => s.At).Should().Equal("inner", "root");
        log[0].Path.Should().Equal(t.Inner, t.Root);
        @event.Target.Should().BeNull("a target that never left its shadow tree is cleared after dispatch");
    }

    [SpecFact]
    public void A_non_bubbling_composed_event_still_runs_at_each_host()
    {
        var t = Build(Open);
        var log = Record("focus", ("inner", t.Inner), ("root", t.Root), ("host", t.Host), ("doc", t.Doc));

        t.Inner.DispatchEvent(new Event("focus", new EventInit(Composed: true)));

        log.Select(s => s.At).Should().Equal("inner", "host");
        log.Select(s => s.Phase).Should().Equal(EventPhase.AtTarget, EventPhase.AtTarget);
    }

    [SpecFact]
    public void ComposedPath_hides_a_closed_tree_from_listeners_outside_it()
    {
        var t = Build(Closed);
        var log = Record("ping", ("inner", t.Inner), ("host", t.Host), ("doc", t.Doc));

        t.Inner.DispatchEvent(new Event("ping", new EventInit(Bubbles: true, Composed: true)));

        log.Select(s => s.At).Should().Equal("inner", "host", "doc");
        log[0].Path.Should().Equal(t.Inner, t.Root, t.Host, t.Body, t.Html, t.Doc);
        log[1].Path.Should().Equal(t.Host, t.Body, t.Html, t.Doc);
        log[2].Path.Should().Equal(t.Host, t.Body, t.Html, t.Doc);
    }

    [SpecFact]
    public void An_event_at_slotted_content_passes_through_its_slot_and_a_closed_slot_is_hidden_outside()
    {
        foreach (var init in new[] { Open, Closed })
        {
            var t = Build(init);
            var slot = (Element)t.Root.AppendChild(t.Doc.CreateElement("slot"));
            var light = (Element)t.Host.AppendChild(t.Doc.CreateElement("b"));
            var log = Record("ping", ("light", light), ("slot", slot), ("root", t.Root), ("host", t.Host), ("doc", t.Doc));

            t.Root.RemoveChild(t.Inner);
            light.DispatchEvent(new Event("ping", new EventInit(Bubbles: true)));

            log.Select(s => s.At).Should().Equal("light", "slot", "root", "host", "doc");
            log.Should().AllSatisfy(s => s.Target.Should().BeSameAs(light));
            log.Select(s => s.Phase).Should().Equal(EventPhase.AtTarget, EventPhase.BubblingPhase, EventPhase.BubblingPhase,
                EventPhase.BubblingPhase, EventPhase.BubblingPhase);
            log[1].Path.Should().Equal(light, slot, t.Root, t.Host, t.Body, t.Html, t.Doc);
            if (init.Mode == ShadowRootMode.Closed)
            {
                log[4].Path.Should().Equal(light, t.Host, t.Body, t.Html, t.Doc);
            }
            else
            {
                log[4].Path.Should().Equal(light, slot, t.Root, t.Host, t.Body, t.Html, t.Doc);
            }
        }
    }

    [SpecFact]
    public void Nested_shadow_trees_retarget_once_per_tree()
    {
        var t = Build(Open);
        var innerRoot = t.Inner.AttachShadow(Closed);
        var deep = (Element)innerRoot.AppendChild(t.Doc.CreateElement("i"));
        var log = Record("ping", ("deep", deep), ("inner", t.Inner), ("host", t.Host), ("doc", t.Doc));

        deep.DispatchEvent(new Event("ping", new EventInit(Bubbles: true, Composed: true)));

        log.Select(s => s.At).Should().Equal("deep", "inner", "host", "doc");
        log.Select(s => s.Target).Should().Equal(deep, t.Inner, t.Host, t.Host);
        log[1].Path.Should().Equal(t.Inner, t.Root, t.Host, t.Body, t.Html, t.Doc);
    }

    [SpecFact]
    public void RelatedTarget_is_retargeted_per_tree_and_a_move_inside_one_tree_does_not_leave_it()
    {
        var t = Build(Open);
        var other = (Element)t.Root.AppendChild(t.Doc.CreateElement("em"));
        var outside = (Element)t.Body.AppendChild(t.Doc.CreateElement("p"));
        var related = new List<(string, EventTarget?)>();
        foreach (var (name, target) in new (string, EventTarget)[] { ("inner", t.Inner), ("host", t.Host), ("doc", t.Doc) })
        {
            target.AddEventListener("mouseover", e => related.Add((name, ((MouseEvent)e).RelatedTarget)));
        }

        t.Inner.DispatchEvent(new MouseEvent("mouseover", new EventInit(Bubbles: true, Composed: true)) { RelatedTarget = outside });
        related.Should().Equal(("inner", outside), ("host", outside), ("doc", outside));

        related.Clear();
        outside.DispatchEvent(new MouseEvent("mouseover", new EventInit(Bubbles: true, Composed: true)) { RelatedTarget = t.Inner });
        related.Should().Equal(("doc", t.Host));

        related.Clear();
        var inside = new MouseEvent("mouseover", new EventInit(Bubbles: true, Composed: true)) { RelatedTarget = other };
        t.Inner.DispatchEvent(inside);
        related.Should().Equal(("inner", other));
        inside.RelatedTarget.Should().BeNull("a related target in a shadow tree is cleared after dispatch");

        related.Clear();
        t.Host.DispatchEvent(new MouseEvent("mouseover", new EventInit(Bubbles: true, Composed: true)) { RelatedTarget = t.Inner });
        related.Should().BeEmpty("the related target retargets to the host, which is the target");
    }

    [SpecFact]
    public void Touch_targets_are_retargeted_per_tree()
    {
        var t = Build(Open);
        var touch = new Touch(1, t.Inner);
        var seen = new List<(string, EventTarget)>();
        t.Inner.AddEventListener("touchstart", e => seen.Add(("inner", ((TouchEvent)e).Touches.Item(0)!.Target)));
        t.Doc.AddEventListener("touchstart", e => seen.Add(("doc", ((TouchEvent)e).Touches.Item(0)!.Target)));

        t.Inner.DispatchEvent(new TouchEvent("touchstart", new EventInit(Bubbles: true, Composed: true)) { Touches = new([touch]) });

        seen.Should().Equal(("inner", t.Inner), ("doc", t.Host));
    }

    [SpecFact]
    public void StopPropagation_inside_the_shadow_tree_keeps_the_event_from_the_host()
    {
        var t = Build(Open);
        var log = Record("ping", ("host", t.Host), ("doc", t.Doc));
        t.Root.AddEventListener("ping", e => e.StopPropagation());

        t.Inner.DispatchEvent(new Event("ping", new EventInit(Bubbles: true, Composed: true)));

        log.Should().BeEmpty();
    }

    [SpecFact]
    public void Capture_listeners_on_a_host_run_at_target_before_the_inner_listeners()
    {
        var t = Build(Open);
        var log = new List<string>();
        t.Doc.AddEventListener("ping", e => log.Add($"doc-{e.EventPhase}"), new AddEventListenerOptions(Capture: true));
        t.Host.AddEventListener("ping", e => log.Add($"host-capture-{e.EventPhase}"), new AddEventListenerOptions(Capture: true));
        t.Host.AddEventListener("ping", e => log.Add($"host-bubble-{e.EventPhase}"));
        t.Inner.AddEventListener("ping", e => log.Add($"inner-{e.EventPhase}"));

        t.Inner.DispatchEvent(new Event("ping", new EventInit(Bubbles: true, Composed: true)));

        log.Should().Equal("doc-CapturingPhase", "host-capture-AtTarget", "inner-AtTarget", "host-bubble-AtTarget");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/forms.html#the-label-element", "4.10.4")]
    public void A_click_inside_a_shadow_tree_activates_a_label_around_its_host()
    {
        var t = Build(Open);
        var label = (Element)t.Body.AppendChild(t.Doc.CreateElement("label"));
        label.AppendChild(t.Host);
        var box = (Element)label.AppendChild(t.Doc.CreateElement("input"));
        box.SetAttribute("type", "checkbox");

        t.Inner.DispatchEvent(new MouseEvent("click", new EventInit(Bubbles: true, Cancelable: true, Composed: true)));

        HtmlFormControls.Checked(box).Should().BeTrue();
    }
}
