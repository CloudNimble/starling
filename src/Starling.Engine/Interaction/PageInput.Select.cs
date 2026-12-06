// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Events;

namespace Starling.Engine;

// Pointer and key input on select elements. A list box selects options under a press and a drag, and fires input
// and change once, on release, as Chrome and Firefox do. A drop-down opens its picker, which takes the pointer and
// the keys until it closes.
public sealed partial class PageInput
{
    // How a press while a picker shows, or the press that opened one, ends.
    private enum PickerPress
    {
        None = 0,

        // The primary press that opened the picker. The page saw it; a release on an option chooses the option.
        Opening,

        // A press on the picker. The page sees neither it nor its release; a release on an option chooses it.
        Inside,

        // A press off the picker, which closed it. The page sees neither it nor its release.
        Outside,
    }

    // [HTML] leaves type-ahead to the user agent; Chrome and Firefox join keys typed within a second.
    private const long TypeAheadMs = 1000;

    private PickerPress _pickerPress;

    private (string Text, long TimeMs)? _typeAhead;

    /// <summary>True while a select's picker shows. Pointer input then goes to the picker, not the page.</summary>
    public bool PickerShows => Picker() is not null;

    // The layout of the open picker, or null when none shows.
    private SelectPickerLayout? Picker()
        => HtmlSelectPicker.Of(_page().Document) is SelectPicker.Open ? SelectPickerLayout.Of(_page()) : null;

    /// <summary>The "update the rendering" check of the open picker: it closes when its select left the document,
    /// became disabled, inert or a list box, or has no box.</summary>
    public void FixUpPicker()
    {
        var document = _page().Document;
        if (!HtmlSelectPicker.CloseIfInvalid(document) && HtmlSelectPicker.Of(document) is SelectPicker.Open && Picker() is null)
        {
            HtmlSelectPicker.Close(document);
        }
    }

    // A press while a picker shows goes to the picker: on it, the press highlights the option under it, and off it,
    // the press closes the picker, as in Chrome. The page sees neither. Returns false when no picker shows.
    private bool PressPicker(PointerInput pointer)
    {
        FixUpPicker();
        if (Picker() is not { } picker)
        {
            return false;
        }

        if (picker.Contains(pointer.X, pointer.Y))
        {
            _pickerPress = PickerPress.Inside;
            HighlightAt(picker, pointer.X, pointer.Y);
        }
        else
        {
            _pickerPress = PickerPress.Outside;
            HtmlSelectPicker.Close(_page().Document);
        }

        return true;
    }

    private void HighlightAt(SelectPickerLayout picker, double x, double y)
    {
        if (picker.OptionAt(x, y) is { } option)
        {
            HtmlSelectPicker.Update(_page().Document, option, picker.FirstRow);
        }
    }

    // The release of a picker press chooses the option under it.
    private void ChooseAt(double x, double y)
    {
        if (Picker() is { } picker && picker.OptionAt(x, y) is { } option)
        {
            HtmlSelectPicker.Choose(option, Dispatch);
        }
    }

    // A wheel turn over the picker scrolls its rows. Returns false off the picker.
    private bool WheelPicker(double x, double y, double deltaY)
    {
        if (Picker() is not { } picker || !picker.Contains(x, y))
        {
            return false;
        }

        var rows = (int)Math.Round(deltaY / picker.RowHeight);
        var first = Math.Clamp(picker.FirstRow + rows, 0, Math.Max(0, picker.Rows.Count - picker.VisibleRows));
        HtmlSelectPicker.Update(_page().Document, picker.State.Highlighted, first);
        HighlightAt(SelectPickerLayout.Of(_page()) ?? picker, x, y);
        return true;
    }

    // Keys while a picker shows go to the picker, as in Chrome, whose picker takes the keyboard: the page sees no key
    // events. Tab closes the picker and then runs as usual. Returns true when the picker took the key.
    private bool PickerKey(string key, EventModifiers modifiers)
    {
        var document = _page().Document;
        FixUpPicker();
        if (HtmlSelectPicker.Of(document) is not SelectPicker.Open open || Picker() is not { } picker)
        {
            return false;
        }

        var select = open.Select;
        var command = (modifiers & (EventModifiers.Control | EventModifiers.Meta)) != 0;
        var alt = (modifiers & EventModifiers.Alt) != 0;
        Element? target = key switch
        {
            "ArrowDown" or "ArrowUp" when alt => null,
            "ArrowDown" => HtmlSelectPicker.Step(select, open.Highlighted, 1),
            "ArrowUp" => HtmlSelectPicker.Step(select, open.Highlighted, -1),
            "Home" => HtmlSelectPicker.Step(select, null, 1),
            "End" => HtmlSelectPicker.Step(select, null, -1),
            "PageDown" => HtmlSelectPicker.Step(select, open.Highlighted, Math.Max(1, picker.VisibleRows - 1)),
            "PageUp" => HtmlSelectPicker.Step(select, open.Highlighted, -Math.Max(1, picker.VisibleRows - 1)),
            _ => null,
        };
        if (target is not null)
        {
            _typeAhead = null;
            Highlight(picker, target);
            return true;
        }

        switch (key)
        {
            case "Tab":
                HtmlSelectPicker.Close(document);
                return false;
            case "Escape":
                HtmlSelectPicker.Close(document);
                return true;
            case " " when _typeAhead is { } typing && _pageTimeMs() - typing.TimeMs < TypeAheadMs:
                break;
            case "Enter" or " " or "F4":
            case "ArrowDown" or "ArrowUp" when alt:
                _typeAhead = null;
                if (open.Highlighted is not { } chosen || !HtmlSelectPicker.Choose(chosen, Dispatch))
                {
                    HtmlSelectPicker.Close(document);
                }

                return true;
        }

        if (!command && !alt && KeyboardKeys.IsCharacter(key) && TypeAhead(select, open.Highlighted, key) is { } match)
        {
            Highlight(picker, match);
        }

        return true;
    }

    private void Highlight(SelectPickerLayout picker, Element option)
        => HtmlSelectPicker.Update(_page().Document, option, picker.FirstRowShowing(picker.RowOf(option)));

    // A character typed at a closed drop-down select chooses the next option whose label it starts, as in Chrome.
    private void TypeAheadClosed(Element? focused, string key, EventModifiers modifiers)
    {
        if (focused is not { LocalName: "select", Namespace: Element.HtmlNamespace } select || HtmlFormControls.IsListBox(select)
            || HtmlFormControls.IsActuallyDisabled(select) || (modifiers & (EventModifiers.Control | EventModifiers.Meta | EventModifiers.Alt)) != 0
            || !KeyboardKeys.IsCharacter(key) || key == " " || HtmlSelectPicker.IsOpen(select))
        {
            return;
        }

        var current = HtmlFormControls.SelectedOptions(select) is [var selected, ..] ? selected : null;
        if (TypeAhead(select, current, key) is { } match && !ReferenceEquals(match, current))
        {
            HtmlFormControls.SetSelectedIndex(select, HtmlFormControls.OptionIndex(match));
            HtmlActivation.FireInputAndChange(select, Dispatch);
        }
    }

    // The enabled option that typed text, joined with the keys typed within the last second, picks: the first from
    // current whose label starts with it, or, while one character repeats, the next after current that starts with
    // it. Labels compare without case.
    private Element? TypeAhead(Element select, Element? current, string key)
    {
        var now = _pageTimeMs();
        var text = _typeAhead is { } typing && now - typing.TimeMs < TypeAheadMs ? typing.Text + key : key;
        _typeAhead = (text, now);
        var repeated = text.AsSpan().TrimStart(text[0]).IsEmpty;
        var prefix = repeated ? text[..1] : text;
        var options = HtmlFormControls.Options(select);
        var start = current is null ? 0 : IndexOf(options, current) + (repeated ? 1 : 0);
        for (var step = 0; step < options.Count; step++)
        {
            var option = options[(start + step + options.Count) % options.Count];
            if (!HtmlFormControls.IsOptionDisabled(option)
                && HtmlFormControls.OptionLabel(option).StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
            {
                return option;
            }
        }

        return null;
    }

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

        // A press on a drop-down opens its picker, as in Chrome. The page saw the press.
        if (!HtmlFormControls.IsListBox(select))
        {
            if (ReferenceEquals(target, select))
            {
                HtmlSelectPicker.Show(select);
                _pickerPress = HtmlSelectPicker.IsOpen(select) ? PickerPress.Opening : PickerPress.None;
            }

            return true;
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
    // end alone. Outside the range, a toggling gesture keeps each option as it was and any other clears it, and
    // a disabled option in a multiple list box keeps its state.
    private static void SelectRange(DragSelection.InListBox drag, IReadOnlyList<Element> options, int end)
    {
        var multiple = drag.Select.HasAttribute("multiple");
        var low = multiple ? Math.Min(drag.Anchor, end) : end;
        var high = multiple ? Math.Max(drag.Anchor, end) : end;
        var selected = options.Count <= 256 ? stackalloc bool[options.Count] : new bool[options.Count];
        for (var i = 0; i < options.Count; i++)
        {
            selected[i] = multiple && HtmlFormControls.IsOptionDisabled(options[i])
                ? HtmlFormControls.OptionSelected(options[i])
                : i >= low && i <= high ? drag.AnchorState : drag.Additive && drag.Before[i];
        }

        HtmlFormControls.SetSelectednessFromUser(drag.Select, options, selected);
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
