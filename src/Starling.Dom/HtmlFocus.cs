// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>HTML §6.6 focus: focusable areas, focus delegates and the focusing
/// steps. Script and dialog focus set the focused element without focus
/// events, as <c>focus()</c> does.</summary>
public static class HtmlFocus
{
    /// <summary>True for an element the user or script can focus: not inert,
    /// not actually disabled, and focusable by default, an editing host or given
    /// a valid <c>tabindex</c>.</summary>
    public static bool IsFocusable(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Namespace != Element.HtmlNamespace || HtmlDialog.IsInert(element)
            || (HtmlFormControls.IsSubmittable(element) && HtmlFormControls.IsActuallyDisabled(element))
            || (element.LocalName == "input" && HtmlFormControls.InputType(element) == "hidden"))
        {
            return false;
        }

        return HasValidTabIndex(element) || Editing.EditingHost.IsEditingHost(element) || element.LocalName switch
        {
            "a" => element.HasAttribute("href"),
            "button" or "input" or "select" or "textarea" => true,
            _ => false,
        };
    }

    /// <summary>The focusing steps: focuses <paramref name="element"/> when it
    /// is focusable, or when <paramref name="evenIfNotFocusable"/> is set, as
    /// for a dialog with nothing focusable inside.</summary>
    internal static void Focus(Element element, bool evenIfNotFocusable = false)
    {
        if (element.OwnerDocument is { } document && element.IsConnectedToDocument
            && (evenIfNotFocusable || IsFocusable(element)))
        {
            document.FocusedElement = element;
        }
    }

    /// <summary>Moves focus to <paramref name="target"/> for user input and runs the HTML focus update steps: a
    /// text control losing focus with an uncommitted changed value fires <c>change</c>, then the old element gets
    /// <c>blur</c> and <c>focusout</c> and the new one <c>focus</c> and <c>focusin</c>. A text control that gains
    /// focus gets its caret at the end. Does nothing when <paramref name="target"/> already has focus, is inert,
    /// is disconnected or is an actually disabled form control.</summary>
    public static void FocusFromUser(Element target)
    {
        ArgumentNullException.ThrowIfNull(target);
        FocusFromUser(target, selectAll: false);
    }

    private static void FocusFromUser(Element target, bool selectAll)
    {
        if (target.OwnerDocument is not { } document || !target.IsConnected
            || ReferenceEquals(document.FocusedElement, target) || HtmlDialog.IsInert(target)
            || (HtmlFormControls.IsFormControl(target) && HtmlFormControls.IsActuallyDisabled(target)))
        {
            return;
        }

        var old = document.FocusedElement;
        if (old is not null)
        {
            HtmlTextEditing.CommitChange(old);
            if (old.FormStateIfAny is { UserEditedValue: true })
            {
                HtmlFormControls.SetUserValidityOf(old, value: true);
            }
        }

        document.FocusedElement = target;
        if (old is not null)
        {
            old.DispatchEvent(FocusEvent("blur", bubbles: false, target, document));
            old.DispatchEvent(FocusEvent("focusout", bubbles: true, target, document));
        }

        if (HtmlFormControls.IsTextControl(target))
        {
            var end = HtmlFormControls.Value(target).Length;
            HtmlFormControls.SetSelectionRange(target, selectAll && target.LocalName == "input" ? 0 : end, end, "none");
        }

        Editing.EditingHost.PlaceCaretOnFocus(target);

        target.DispatchEvent(FocusEvent("focus", bubbles: false, old, document));
        target.DispatchEvent(FocusEvent("focusin", bubbles: true, old, document));
    }

    // [UI Events] focus events the user agent dispatches are composed.
    private static FocusEvent FocusEvent(string type, bool bubbles, EventTarget? related, Document document)
        => new(type, new EventInit(Bubbles: bubbles, Composed: true))
        {
            RelatedTarget = related,
            View = document.WindowTarget,
            IsTrusted = true,
        };

    /// <summary>[HTML] sequential focus navigation for Tab and Shift+Tab. Positive <c>tabindex</c> values come
    /// first in ascending order, then <c>tabindex</c> 0 and focusable-by-default elements in tree order. A radio
    /// group is one stop: its checked button, or the first button reached when none is checked. A text
    /// input reached this way has its text selected. The ends wrap because there is no browser chrome to move to.</summary>
    public static void NavigateSequentially(Document document, bool backward)
    {
        ArgumentNullException.ThrowIfNull(document);
        var order = new List<(Element Element, int Index)>();
        foreach (var element in document.DescendantElements())
        {
            var index = SequentialTabIndex(element);
            if (index >= 0 && !HtmlDialog.IsInert(element))
            {
                order.Add((element, index));
            }
        }

        if (order.Count == 0)
        {
            return;
        }

        // A stable sort keeps tree order among equal indexes.
        var sorted = order.OrderBy(static entry => entry.Index == 0 ? int.MaxValue : entry.Index)
            .Select(static entry => entry.Element).ToList();
        var focused = document.FocusedElement;
        var current = focused is null ? -1 : sorted.IndexOf(focused);
        var step = backward ? sorted.Count - 1 : 1;
        var position = current < 0 ? (backward ? 0 : sorted.Count - 1) : current;
        for (var visited = 0; visited < sorted.Count; visited++)
        {
            position = (position + step) % sorted.Count;
            var candidate = sorted[position];
            if (ReferenceEquals(candidate, focused))
            {
                return;
            }

            if (IsSkippedRadio(candidate, focused))
            {
                continue;
            }

            FocusFromUser(candidate, selectAll: true);
            return;
        }
    }

    // A radio in the focused radio's group, or an unchecked radio whose group has a checked member.
    private static bool IsSkippedRadio(Element candidate, Element? focused)
    {
        if (candidate.LocalName != "input" || HtmlFormControls.InputType(candidate) != "radio")
        {
            return false;
        }

        var groupHasChecked = false;
        foreach (var other in HtmlFormControls.OtherRadioGroupMembers(candidate))
        {
            if (ReferenceEquals(other, focused))
            {
                return true;
            }

            groupHasChecked |= HtmlFormControls.Checked(other);
        }

        return groupHasChecked && !HtmlFormControls.Checked(candidate);
    }

    // The element's place in the sequential focus order, or -1 when it is not in it.
    private static int SequentialTabIndex(Element element)
    {
        if ((HtmlFormControls.IsFormControl(element) && HtmlFormControls.IsActuallyDisabled(element))
            || (element.LocalName == "input" && HtmlFormControls.InputType(element) == "hidden"))
        {
            return -1;
        }

        if (element.GetAttribute("tabindex") is { } attribute
            && int.TryParse(attribute.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index))
        {
            return index < 0 ? -1 : index;
        }

        return element.LocalName switch
        {
            "a" => element.HasAttribute("href") ? 0 : -1,
            "button" or "input" or "select" or "textarea" => 0,
            _ => Editing.EditingHost.IsEditingHost(element) && element.ParentNode is not Document ? 0 : -1,
        };
    }

    /// <summary>The first focusable descendant of <paramref name="root"/> with
    /// an <c>autofocus</c> attribute, or null.</summary>
    internal static Element? AutofocusDelegate(Element root)
        => root.DescendantElements().FirstOrDefault(static e => e.HasAttribute("autofocus") && IsFocusable(e));

    /// <summary>The focus delegate of <paramref name="root"/>: its autofocus
    /// delegate, else its first focusable descendant, or null.</summary>
    internal static Element? FocusDelegate(Element root)
        => AutofocusDelegate(root) ?? root.DescendantElements().FirstOrDefault(IsFocusable);

    /// <summary>True when the document's focused element is
    /// <paramref name="element"/> or inside it.</summary>
    internal static bool HoldsFocus(Element element)
    {
        for (Node? node = element.OwnerDocument?.FocusedElement; node is not null; node = node.ParentNode ?? (node as ShadowRoot)?.Host)
        {
            if (ReferenceEquals(node, element))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasValidTabIndex(Element element)
        => element.GetAttribute("tabindex") is { } value
            && int.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
}
