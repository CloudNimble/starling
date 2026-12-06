// SPDX-License-Identifier: Apache-2.0
using System.Text;

using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>HTML §6.7.2 access keys. Starling binds an element's assigned
/// access key to Alt+Shift plus the key.</summary>
public static class HtmlAccessKeys
{
    private const string Modifiers = "Alt+Shift+";

    /// <summary>The element's assigned access key in upper case: the first
    /// token of its <c>accesskey</c> attribute that is one letter or digit, or
    /// null when it has none.</summary>
    public static string? AssignedKey(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Namespace != Element.HtmlNamespace || element.GetAttribute("accesskey") is not { Length: > 0 } value)
        {
            return null;
        }

        foreach (var token in value.Split([' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Rune.DecodeFromUtf16(token, out var rune, out var consumed) == System.Buffers.OperationStatus.Done
                && consumed == token.Length && Rune.IsLetterOrDigit(rune))
            {
                return token.ToUpperInvariant();
            }
        }

        return null;
    }

    /// <summary>HTML <c>accessKeyLabel</c>: the key combination of the assigned
    /// access key, or the empty string.</summary>
    public static string Label(Element element) => AssignedKey(element) is { } key ? Modifiers + key : string.Empty;

    /// <summary>Runs the access key of <paramref name="key"/> pressed with
    /// Alt+Shift: the first element in tree order with that assigned key gets
    /// keyboard focus when focusable, then a trusted click, both fired through
    /// <paramref name="dispatch"/>. Returns false when no element has it.</summary>
    public static bool Trigger(Document document, string key, Action<EventTarget, Event> dispatch)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(dispatch);
        var wanted = key.ToUpperInvariant();
        var element = document.DescendantElements().FirstOrDefault(e => AssignedKey(e) == wanted && !HtmlDialog.IsInert(e));
        if (element is null)
        {
            return false;
        }

        if (HtmlFocus.IsFocusable(element))
        {
            HtmlFocus.FocusFromUser(element, FocusTrigger.Keyboard, dispatch);
        }

        HtmlActivation.ClickFromUser(element, dispatch);
        return true;
    }
}
