// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom;

/// <summary>
/// Trusted Types [[ScriptText]] of HTML <c>script</c> elements: the text the
/// parser gave the element, or the last text that passed a Trusted Types check
/// through <c>text</c>, <c>textContent</c> or <c>innerText</c>. Before running
/// an inline script, text that differs from it must pass the check again.
/// </summary>
internal static class ScriptTextSlot
{
    private static readonly ConditionalWeakTable<Element, string> Slots = [];

    /// <summary>The slot's value, or the empty string when nothing set it.</summary>
    public static string Get(Element script) => Slots.TryGetValue(script, out var text) ? text : "";

    public static void Set(Element script, string text) => Slots.AddOrUpdate(script, text);

    /// <summary>Copies the slot to a clone, as the script cloning steps do.</summary>
    public static void Copy(Element from, Element to)
    {
        if (Slots.TryGetValue(from, out var text))
        {
            Slots.AddOrUpdate(to, text);
        }
    }
}
