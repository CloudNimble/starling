// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting;

public sealed class FrameContext
{
    public FrameContext(Element frame)
    {
        Frame = frame ?? throw new ArgumentNullException(nameof(frame));
        Document = BuildBlankDocument();
        DocumentUrl = "about:blank";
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
