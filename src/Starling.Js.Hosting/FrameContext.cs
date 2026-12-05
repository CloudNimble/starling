// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;

namespace Starling.Js.Hosting;

public sealed class FrameContext
{
    private static readonly ConditionalWeakTable<Document, FrameContext> Containers = [];

    public FrameContext(Element frame)
    {
        Frame = frame ?? throw new ArgumentNullException(nameof(frame));
        Document = BuildBlankDocument();
        DocumentUrl = "about:blank";
        Containers.AddOrUpdate(Document, this);
    }

    public Element Frame
    {
        get;
    }
    public Document Document
    {
        get; private set;
    }
    public string DocumentUrl
    {
        get; private set;
    }

    public static bool IsFrameElement(Element element) => element.LocalName.Equals("iframe", StringComparison.OrdinalIgnoreCase)
        || element.LocalName.Equals("frame", StringComparison.OrdinalIgnoreCase);

    public void Replace(Document document, string url)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        Document = document;
        DocumentUrl = url;
        Containers.AddOrUpdate(document, this);
    }

    /// <summary>The frame element whose nested document is <paramref name="document"/>; null for a top-level document.</summary>
    public static Element? FrameOf(Document document) =>
        Containers.TryGetValue(document, out var context) && ReferenceEquals(context.Document, document) ? context.Frame : null;

    /// <summary>HTML "ancestor origins list": the origins of the documents that
    /// contain <paramref name="document"/>, nearest first. Empty for a top-level document.</summary>
    public static IReadOnlyList<string> AncestorOrigins(Document document)
    {
        var origins = new List<string>();
        for (var container = Containers.TryGetValue(document, out var frame) ? frame.Frame.OwnerDocument : null;
            container is not null;
            container = Containers.TryGetValue(container, out frame) ? frame.Frame.OwnerDocument : null)
        {
            origins.Add(DocumentAddress.For(container)?.Origin ?? "null");
        }

        return origins;
    }

    public static Document BuildBlankDocument()
    {
        var doc = new Document { IsHtml = true };
        var html = doc.CreateElement("html");
        html.AppendChild(doc.CreateElement("head"));
        html.AppendChild(doc.CreateElement("body"));
        doc.AppendChild(html);
        return doc;
    }
}
