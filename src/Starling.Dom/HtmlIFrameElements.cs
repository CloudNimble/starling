// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom;

/// <summary>The iframe attribute change steps for <c>srcdoc</c>, which the host
/// that loads frames handles.</summary>
public static class HtmlIFrameElements
{
    private static readonly ConditionalWeakTable<Document, Action<Element>> Handlers = new();

    /// <summary>Runs <paramref name="srcdocChanged"/> when a connected iframe of
    /// <paramref name="document"/> gains, changes or loses its <c>srcdoc</c> attribute.</summary>
    public static void Attach(Document document, Action<Element> srcdocChanged)
    {
        ArgumentNullException.ThrowIfNull(document);
        Handlers.AddOrUpdate(document, srcdocChanged);
    }

    internal static void AttributeChanged(Element element, string localName)
    {
        if (localName == "srcdoc" && element.LocalName == "iframe" && element.IsConnected
            && element.OwnerDocument is { } document && Handlers.TryGetValue(document, out var handler))
        {
            handler(element);
        }
    }
}
