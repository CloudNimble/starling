// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;

namespace Starling.Dom;

/// <summary>The iframe attribute change steps for <c>srcdoc</c>, which the host
/// that loads frames handles.</summary>
public static class HtmlIFrameElements
{
    private static readonly ConditionalWeakTable<Document, Handler> Handlers = new();

    /// <summary>Runs <paramref name="srcdocChanged"/> when a connected iframe of
    /// <paramref name="document"/> gains, changes or loses its <c>srcdoc</c> attribute,
    /// and <paramref name="nameChanged"/> when a connected iframe or frame does so for its <c>name</c>.</summary>
    public static void Attach(Document document, Action<Element> srcdocChanged, Action<Element> nameChanged)
    {
        ArgumentNullException.ThrowIfNull(document);
        Handlers.AddOrUpdate(document, new Handler(srcdocChanged, nameChanged));
    }

    internal static void AttributeChanged(Element element, string localName)
    {
        if (!element.IsConnected || element.OwnerDocument is not { } document || !Handlers.TryGetValue(document, out var handler))
        {
            return;
        }

        if (localName == "srcdoc" && element.LocalName == "iframe")
        {
            handler.SrcdocChanged(element);
        }
        else if (localName == "name" && element.LocalName is "iframe" or "frame")
        {
            handler.NameChanged(element);
        }
    }

    private sealed record Handler(Action<Element> SrcdocChanged, Action<Element> NameChanged);
}
