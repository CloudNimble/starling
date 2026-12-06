// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>HTML §6.6 focus: focusable areas, focus delegates, the focusing and unfocusing steps with their focus
/// events, and the focus fixup. Script, dialogs, popovers, access keys and host input share these steps. A null
/// <see cref="Document.FocusedElement"/> means the viewport has focus.</summary>
public static class HtmlFocus
{
    /// <summary>True for an element the user or script can focus: not inert,
    /// not actually disabled, and focusable by default, an editing host or given
    /// a valid <c>tabindex</c>. Rendering is not checked here; the host's focus fixup
    /// blurs a focused element that is no longer rendered.</summary>
    public static bool IsFocusable(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (HtmlDialog.IsInert(element))
        {
            return false;
        }

        // SVG and MathML elements take focus through tabindex.
        if (element.Namespace != Element.HtmlNamespace)
        {
            return HasValidTabIndex(element);
        }

        if ((HtmlFormControls.IsSubmittable(element) && HtmlFormControls.IsActuallyDisabled(element))
            || (element.LocalName == "input" && HtmlFormControls.InputType(element) == "hidden"))
        {
            return false;
        }

        return HasValidTabIndex(element) || Editing.EditingHost.IsEditingHost(element) || element.LocalName switch
        {
            "a" => element.HasAttribute("href"),
            "button" or "input" or "select" or "textarea" => true,
            "summary" => ReflectedAttributes.IsSummaryForParentDetails(element),
            _ => false,
        };
    }

    /// <summary>The focusing steps with focus trigger "other", as <c>focus()</c> runs them. An element that is not
    /// focusable, not connected or inert is ignored. Fires <c>blur</c> and <c>focusout</c> at the element that loses
    /// focus, then <c>focus</c> and <c>focusin</c> at <paramref name="element"/>. Returns true when
    /// <paramref name="element"/> holds focus afterwards.</summary>
    public static bool Focus(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return Focus(element, evenIfNotFocusable: false, FocusConvention.None);
    }

    /// <summary>The focusing steps for a host request to focus <paramref name="element"/>, as
    /// <see cref="Focus(Element)"/> runs them. A text control that gains focus this way gets its caret at the end,
    /// as a user's focus does.</summary>
    public static bool FocusFromUser(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return Focus(element, evenIfNotFocusable: false, FocusConvention.CaretAtEnd);
    }

    /// <summary>The focus a press of the primary button gives: the nearest flat-tree inclusive ancestor of
    /// <paramref name="hit"/> that is focusable gets focus, or the viewport does when there is none. A null hit
    /// focuses the viewport of <paramref name="document"/>.</summary>
    public static void FocusFromPointer(Document document, Element? hit)
    {
        ArgumentNullException.ThrowIfNull(document);
        for (Node? node = hit; node is not null; node = node.ParentNode is ShadowRoot root ? root.Host : node.ParentNode)
        {
            if (node is Element candidate && IsFocusable(candidate))
            {
                Focus(candidate, evenIfNotFocusable: false, FocusConvention.CaretAtEnd);
                return;
            }
        }

        FocusViewport(document);
    }

    /// <summary>The unfocusing steps, as <c>blur()</c> runs them: when <paramref name="element"/> has focus, the
    /// viewport takes it and <c>blur</c> and <c>focusout</c> fire at the element.</summary>
    public static void Unfocus(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.OwnerDocument is { } document && ReferenceEquals(document.FocusedElement, element)
            && !HtmlDialog.IsInert(element))
        {
            FocusViewport(document);
        }
    }

    /// <summary>The focus fixup that "update the rendering" runs: when the focused element is no longer connected,
    /// focusable or rendered, the viewport takes focus and <c>blur</c> and <c>focusout</c> fire at the element.
    /// <paramref name="focusedElementIsRendered"/> is whether the host's layout has a box for the focused
    /// element.</summary>
    public static void FixUp(Document document, bool focusedElementIsRendered)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.FocusedElement is { } focused
            && (!focusedElementIsRendered || !focused.IsConnectedToDocument || !IsFocusable(focused)))
        {
            FocusViewport(document);
        }
    }

    /// <summary>The focusing steps for <paramref name="element"/>. With
    /// <paramref name="evenIfNotFocusable"/> set, an element that is not focusable still takes focus, as a dialog
    /// with nothing focusable inside does.</summary>
    internal static bool Focus(Element element, bool evenIfNotFocusable)
        => Focus(element, evenIfNotFocusable, FocusConvention.None);

    private static bool Focus(Element element, bool evenIfNotFocusable, FocusConvention convention)
    {
        if (element.OwnerDocument is not { } document || !element.IsConnectedToDocument || HtmlDialog.IsInert(element)
            || !(evenIfNotFocusable || IsFocusable(element)))
        {
            return false;
        }

        if (ReferenceEquals(document.FocusedElement, element))
        {
            return true;
        }

        var old = document.FocusedElement;
        if (old is not null)
        {
            Blur(document, old, related: element);

            // A blur listener can move focus or take the element out of the document.
            if (document.FocusedElement is not null || !element.IsConnectedToDocument)
            {
                return ReferenceEquals(document.FocusedElement, element);
            }
        }

        // [HTML] "apply any relevant platform-specific conventions for focusing new focus target".
        if (convention is not FocusConvention.None && HtmlFormControls.IsTextControl(element))
        {
            var end = HtmlFormControls.Value(element).Length;
            var start = convention is FocusConvention.SelectAll && element.LocalName == "input" ? 0 : end;
            HtmlFormControls.SetSelectionRange(element, start, end, "none");
        }

        document.FocusedElement = element;
        Editing.EditingHost.PlaceCaretOnFocus(element);
        Fire(element, "focus", bubbles: false, related: old);
        Fire(element, "focusin", bubbles: true, related: old);
        return ReferenceEquals(document.FocusedElement, element);
    }

    /// <summary>The focusing steps for the document's viewport: the focused element, if any, loses focus with no
    /// related target.</summary>
    internal static void FocusViewport(Document document)
    {
        if (document.FocusedElement is { } old)
        {
            Blur(document, old, related: null);
        }
    }

    /// <summary>HTML node removing steps: when the focused element leaves the document with
    /// <paramref name="removed"/>, the viewport takes focus. No blur fires.</summary>
    internal static void Removed(Node removed, Document document)
    {
        for (Node? node = document.FocusedElement; node is not null; node = node.ParentNode ?? (node as ShadowRoot)?.Host)
        {
            if (ReferenceEquals(node, removed))
            {
                document.FocusedElement = null;
                return;
            }
        }
    }

    // The old-chain half of the focus update steps. The element loses focus before its blur fires, as UI Events
    // requires, so activeElement reads the body inside blur and focusout listeners.
    private static void Blur(Document document, Element old, Element? related)
    {
        HtmlTextEditing.CommitChange(old);
        if (old.FormStateIfAny is { UserEditedValue: true })
        {
            HtmlFormControls.SetUserValidityOf(old, value: true);
        }

        document.FocusedElement = null;
        Fire(old, "blur", bubbles: false, related);
        Fire(old, "focusout", bubbles: true, related);
    }

    private static void Fire(Element target, string type, bool bubbles, Element? related)
        => target.DispatchEvent(new FocusEvent(type, new EventInit(Bubbles: bubbles, Composed: true))
        {
            RelatedTarget = related,
            View = target.OwnerDocument?.WindowTarget,
            IsTrusted = true,
        });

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

            Focus(candidate, evenIfNotFocusable: false, FocusConvention.SelectAll);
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

    // What a focus move does to a text control's selection besides moving focus.
    private enum FocusConvention
    {
        None = 0,
        CaretAtEnd,
        SelectAll,
    }

    private static bool HasValidTabIndex(Element element)
        => element.GetAttribute("tabindex") is { } value
            && int.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
}
