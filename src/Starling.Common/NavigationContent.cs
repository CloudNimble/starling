// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Encoding;

namespace Starling.Common;

/// <summary>HTML "loading a document": the kind of document a navigation response becomes, with the
/// decoded body it parses from.</summary>
public abstract record NavigationContent
{
    private NavigationContent()
    {
    }

    /// <summary>An HTML document.</summary>
    public sealed record Html(DecodedHtml Body) : NavigationContent;

    /// <summary>An XML document of <paramref name="ContentType"/>.</summary>
    public sealed record Xml(DecodedHtml Body, string ContentType) : NavigationContent;

    /// <summary>A text document: the body in a <c>pre</c> element.</summary>
    public sealed record Text(DecodedHtml Body, string ContentType) : NavigationContent;

    /// <summary>An image document. The <c>img</c> element decodes <paramref name="Body"/>.</summary>
    public sealed record Image(byte[] Body, string ContentType) : NavigationContent;

    /// <summary>A media document with an <c>audio</c> element. The element does not read the body.</summary>
    public sealed record Audio(string ContentType) : NavigationContent;

    /// <summary>A media document with a <c>video</c> element. The element does not read the body.</summary>
    public sealed record Video(string ContentType) : NavigationContent;
}
