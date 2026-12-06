// SPDX-License-Identifier: Apache-2.0
using System.Globalization;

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
