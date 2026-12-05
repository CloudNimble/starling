// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using Starling.Dom;

namespace Starling.Bindings;

/// <summary>Which element interfaces an element implements. Every element shares the
/// <see cref="Element"/> type, so the interface follows from namespace and local name.</summary>
internal static class ElementInterfaces
{
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string MathMLNamespace = "http://www.w3.org/1998/Math/MathML";

    private static readonly FrozenDictionary<string, string> ParentByInterface =
        Generated.DeclarativeMembersGenerated.HtmlInterfaces.ToFrozenDictionary(i => i.Interface, i => i.Parent, StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> InterfaceByTag =
        Generated.DeclarativeMembersGenerated.HtmlTags.ToFrozenDictionary(t => t.Tag, t => t.Interface, StringComparer.Ordinal);

    public static bool Implements(Element element, string interfaceName)
    {
        switch (interfaceName)
        {
            case "Element":
                return true;
            case "SVGElement":
                return element.Namespace == SvgNamespace;
            case "MathMLElement":
                return element.Namespace == MathMLNamespace;
        }

        if (element.Namespace != Element.HtmlNamespace)
        {
            return false;
        }

        for (string? current = HtmlInterface(element); current is not null; current = ParentByInterface.GetValueOrDefault(current))
        {
            if (current == interfaceName)
            {
                return true;
            }
        }

        return false;
    }

    // Matches the prototype choice in DomWrappers: a valid custom element name has the HTMLElement
    // interface, and any other unknown tag is an HTMLUnknownElement.
    private static string HtmlInterface(Element element) =>
        InterfaceByTag.TryGetValue(element.LocalName, out var name) ? name
            : CustomElementNames.IsValid(element.LocalName) && element.CustomElementState is not (CustomElementState.Uncustomized or CustomElementState.Failed) ? "HTMLElement"
            : "HTMLUnknownElement";
}
