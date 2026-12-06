// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Events;

namespace Starling.Engine;

// Pointer input on select elements. A list box selects options under a press and a drag, and fires input and
// change once, on release, as Chrome and Firefox do.
public sealed partial class PageInput
{
    // The option a later Shift press extends a multiple list box's selection from.
    private (Element Select, Element Option)? _listBoxAnchor;

    // A primary press on a select's option, group label or padding. Returns false when the press is not on a
    // select it operates, so it selects text as usual.
    private bool PressSelect(Element target, EventModifiers modifiers)
    {
        if (SelectAt(target) is not { } select || HtmlFormControls.IsActuallyDisabled(select) || HtmlDialog.IsInert(select))
        {
            return false;
        }

        if (!HtmlFormControls.IsListBox(select))
        {
            return false;
        }

        var options = HtmlFormControls.Options(select);
        var before = new bool[options.Count];
        for (var i = 0; i < options.Count; i++)
        {
            before[i] = HtmlFormControls.OptionSelected(options[i]);
        }

        var pressed = target.LocalName == "option" ? IndexOf(options, target) : -1;
        if (pressed < 0 || HtmlFormControls.IsOptionDisabled(options[pressed]))
        {
            _drag = new DragSelection.InListBox(select, before, Anchor: -1, AnchorState: true, Additive: true);
            return true;
        }

        var multiple = select.HasAttribute("multiple");
        var toggle = multiple && (modifiers & (EventModifiers.Control | EventModifiers.Meta)) != 0;
        var extend = multiple && (modifiers & EventModifiers.Shift) != 0;
        var anchor = pressed;
        if (extend && _listBoxAnchor is { } kept && ReferenceEquals(kept.Select, select) && IndexOf(options, kept.Option) is >= 0 and var keptIndex)
        {
            anchor = keptIndex;
        }
        else
        {
            _listBoxAnchor = (select, options[pressed]);
        }

        var gesture = new DragSelection.InListBox(select, before, anchor, AnchorState: !toggle || extend || !before[pressed], Additive: toggle);
        _drag = gesture;
        SelectRange(gesture, options, pressed);
        return true;
    }

    // A drag over a list box's options selects from the pressed option to the one under the pointer.
    private void ExtendListBoxDrag(DragSelection.InListBox drag, double x, double y)
    {
        if (drag.Anchor < 0 || !drag.Select.IsConnectedToDocument || _hitTest(x, y) is not { LocalName: "option" } option
            || !ReferenceEquals(HtmlFormControls.SelectOf(option), drag.Select))
        {
            return;
        }

        var options = HtmlFormControls.Options(drag.Select);
        if (options.Count == drag.Before.Length && IndexOf(options, option) is >= 0 and var end
            && !HtmlFormControls.IsOptionDisabled(option))
        {
            SelectRange(drag, options, end);
        }
    }

    // The release of a list box press fires input and change when the selection differs from before the press.
    private void ReleaseListBox(DragSelection.InListBox drag)
    {
        if (!drag.Select.IsConnectedToDocument)
        {
            return;
        }

        var options = HtmlFormControls.Options(drag.Select);
        var changed = options.Count != drag.Before.Length;
        for (var i = 0; !changed && i < options.Count; i++)
        {
            changed = HtmlFormControls.OptionSelected(options[i]) != drag.Before[i];
        }

        if (changed)
        {
            HtmlActivation.FireInputAndChange(drag.Select, Dispatch);
        }
    }

    // Gives the enabled options between the anchor and end the anchor's state. A single-choice list box selects
    // end alone. Outside the range, a toggling gesture keeps each option as it was and any other clears it.
    private static void SelectRange(DragSelection.InListBox drag, IReadOnlyList<Element> options, int end)
    {
        if (!drag.Select.HasAttribute("multiple"))
        {
            HtmlFormControls.SetSelectedIndex(drag.Select, end);
            return;
        }

        var low = Math.Min(drag.Anchor, end);
        var high = Math.Max(drag.Anchor, end);
        var changed = false;
        for (var i = 0; i < options.Count; i++)
        {
            var option = options[i];
            if (HtmlFormControls.IsOptionDisabled(option))
            {
                continue;
            }

            var selected = i >= low && i <= high ? drag.AnchorState : drag.Additive && drag.Before[i];
            if (HtmlFormControls.OptionSelected(option) != selected)
            {
                option.FormState.SetSelectedness(selected, dirty: true);
                changed = true;
            }
        }

        if (changed)
        {
            drag.Select.NoteFormStateChanged();
        }
    }

    // The select an element under the pointer belongs to: the select itself, or the one listing an option or
    // holding an optgroup.
    private static Element? SelectAt(Element target) => target switch
    {
        { LocalName: "select", Namespace: Element.HtmlNamespace } => target,
        { LocalName: "option", Namespace: Element.HtmlNamespace } => HtmlFormControls.SelectOf(target),
        { LocalName: "optgroup", Namespace: Element.HtmlNamespace, ParentElement: { LocalName: "select", Namespace: Element.HtmlNamespace } select } => select,
        _ => null,
    };

    private static int IndexOf(IReadOnlyList<Element> options, Element option)
    {
        for (var i = 0; i < options.Count; i++)
        {
            if (ReferenceEquals(options[i], option))
            {
                return i;
            }
        }

        return -1;
    }
}
