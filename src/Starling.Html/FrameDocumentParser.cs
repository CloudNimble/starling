// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Encoding;
using Starling.Dom;

namespace Starling.Html;

public static class FrameDocumentParser
{
    /// <summary>Parses a frame's document, restricted by <paramref name="sandboxingFlags"/>.
    /// A document whose sandbox blocks script parses <c>noscript</c> as markup.</summary>
    public static Document Parse(DecodedHtml body, string contentType, SandboxingFlagSet sandboxingFlags)
    {
        var document = contentType.Contains("xml", StringComparison.OrdinalIgnoreCase) || contentType.Contains("xhtml", StringComparison.OrdinalIgnoreCase)
            ? ParseXml(body.Text)
            : HtmlParser.ParseNavigatedDocument(body.Text, scriptingEnabled: !sandboxingFlags.Has(SandboxingFlag.Scripts));
        document.ApplySandboxingFlags(sandboxingFlags);
        document.CharacterSet = body.EncodingName;
        return document;
    }

    public static IEnumerable<Element> ClassicScripts(Document document)
    {
        foreach (var node in document.Descendants())
        {
            if (node is Element { LocalName: "script" } script)
            {
                var type = script.GetAttribute("type");
                if (string.IsNullOrEmpty(type) || type.Equals("text/javascript", StringComparison.OrdinalIgnoreCase) || type.Equals("application/javascript", StringComparison.OrdinalIgnoreCase))
                {
                    yield return script;
                }
            }
        }
    }

    /// <summary>Parses <paramref name="body"/> as a namespace-aware XML
    /// document. A well-formedness error gives a document whose only child is a
    /// <c>parsererror</c> element.</summary>
    internal static Document ParseXml(string body)
    {
        var doc = new Document { IsHtml = false };
        try
        {
            var settings = new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Parse,
                ValidationType = System.Xml.ValidationType.None,
                IgnoreWhitespace = false,
                IgnoreComments = false,
                IgnoreProcessingInstructions = false,
                CheckCharacters = false,
                XmlResolver = null, // never fetch external DTDs
            };
            using var sr = new System.IO.StringReader(body);
            using var reader = System.Xml.XmlReader.Create(sr, settings);
            Node current = doc;
            var stack = new Stack<Node>();
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case System.Xml.XmlNodeType.Element:
                        {
                            var qname = string.IsNullOrEmpty(reader.Prefix) ? reader.LocalName : reader.Prefix + ":" + reader.LocalName;
                            var ns = string.IsNullOrEmpty(reader.NamespaceURI) ? null : reader.NamespaceURI;
                            var el = doc.CreateElementNS(ns, qname);
                            var empty = reader.IsEmptyElement;
                            if (reader.HasAttributes)
                            {
                                for (var i = 0; i < reader.AttributeCount; i++)
                                {
                                    reader.MoveToAttribute(i);
                                    var aname = string.IsNullOrEmpty(reader.Prefix) ? reader.LocalName : reader.Prefix + ":" + reader.LocalName;
                                    if (aname == "is" && string.IsNullOrEmpty(reader.NamespaceURI) && el.IsValue is null)
                                    {
                                        el.SetIsValue(reader.Value);
                                    }

                                    el.SetAttributeNS(reader.NamespaceURI, aname, reader.Value);
                                }
                                reader.MoveToElement();
                            }
                            current.AppendChild(el);
                            if (!empty)
                            {
                                stack.Push(current);
                                current = el;
                            }
                            break;
                        }
                    case System.Xml.XmlNodeType.EndElement:
                        if (stack.Count > 0)
                        {
                            current = stack.Pop();
                        }

                        break;
                    case System.Xml.XmlNodeType.Text:
                    case System.Xml.XmlNodeType.Whitespace:
                    case System.Xml.XmlNodeType.SignificantWhitespace:
                        // Whitespace around the document element is not part of the tree.
                        if (current is not Document)
                        {
                            current.AppendChild(doc.CreateTextNode(reader.Value));
                        }

                        break;
                    case System.Xml.XmlNodeType.CDATA:
                        current.AppendChild(doc.CreateCDataSection(reader.Value));
                        break;
                    case System.Xml.XmlNodeType.Comment:
                        current.AppendChild(doc.CreateComment(reader.Value));
                        break;
                    case System.Xml.XmlNodeType.ProcessingInstruction:
                        current.AppendChild(doc.CreateProcessingInstruction(reader.Name, reader.Value));
                        break;
                    case System.Xml.XmlNodeType.DocumentType:
                        doc.AppendChild(doc.CreateDocumentType(reader.Name,
                            reader.GetAttribute("PUBLIC") ?? "", reader.GetAttribute("SYSTEM") ?? ""));
                        break;
                }
            }
        }
        catch (System.Xml.XmlException)
        {
            // Not well-formed: browsers replace the document with a parsererror tree.
            while (doc.FirstChild is { } c)
            {
                c.RemoveFromParent();
            }

            doc.AppendChild(doc.CreateElementNS(
                "http://www.mozilla.org/newlayout/xml/parsererror.xml", "parsererror"));
        }
        return doc;
    }
}
