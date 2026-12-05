// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.XPath;

/// <summary>§2.3 node tests.</summary>
internal abstract record XPathNodeTest
{
    /// <summary>Whether <paramref name="node"/> passes the test.</summary>
    /// <param name="node">A node on the step's axis.</param>
    /// <param name="principalAttribute">True on the attribute axis, whose principal node type is
    /// attribute. Every other axis that can match here has the element principal node type.</param>
    public abstract bool Matches(Node node, bool principalAttribute);

    protected static bool IsPrincipal(Node node, bool principalAttribute) =>
        principalAttribute ? node is AttrNode : node is Element;

    /// <summary><c>*</c>: any node of the principal node type.</summary>
    public sealed record AnyName : XPathNodeTest
    {
        public override bool Matches(Node node, bool principalAttribute) => IsPrincipal(node, principalAttribute);
    }

    /// <summary><c>prefix:*</c>, with the prefix resolved to a namespace URI.</summary>
    public sealed record AnyLocalName(string Namespace) : XPathNodeTest
    {
        public override bool Matches(Node node, bool principalAttribute) => node switch
        {
            Element element when !principalAttribute => element.Namespace == Namespace,
            AttrNode attr when principalAttribute => attr.Namespace == Namespace,
            _ => false,
        };
    }

    /// <summary>A QName. <see cref="Namespace"/> is null for a QName without a prefix.</summary>
    public sealed record QualifiedName(string? Namespace, string LocalName) : XPathNodeTest
    {
        public override bool Matches(Node node, bool principalAttribute) => node switch
        {
            Element element when !principalAttribute => MatchesElement(element),
            AttrNode attr when principalAttribute => attr.LocalName == LocalName && attr.Namespace == Namespace,
            _ => false,
        };

        // The HTML Standard's "Interactions with XPath and XSLT" makes the HTML namespace the
        // default element namespace when the context node is from an HTML DOM. The standard does not
        // fold case. Browsers do fold it for unprefixed tests against HTML elements in HTML documents,
        // so //DIV finds div elements. Prefixed tests and attribute tests stay case-sensitive.
        private bool MatchesElement(Element element)
        {
            if (element.OwnerDocument?.IsHtml == true)
            {
                if (Namespace is null && element.Namespace == Element.HtmlNamespace)
                {
                    return AsciiEqualsIgnoreCase(element.LocalName, LocalName);
                }

                if (Namespace is null)
                {
                    return false;
                }
            }

            return element.LocalName == LocalName && element.Namespace == (Namespace ?? "");
        }
    }

    public sealed record AnyNode : XPathNodeTest
    {
        public override bool Matches(Node node, bool principalAttribute) => true;
    }

    /// <summary><c>text()</c>. CDATA sections are text nodes in the XPath data model.</summary>
    public sealed record TextNode : XPathNodeTest
    {
        public override bool Matches(Node node, bool principalAttribute) => node is Text;
    }

    public sealed record CommentNode : XPathNodeTest
    {
        public override bool Matches(Node node, bool principalAttribute) => node is Comment;
    }

    /// <summary><c>processing-instruction()</c>, optionally with a target literal.</summary>
    public sealed record ProcessingInstructionNode(string? Target) : XPathNodeTest
    {
        public override bool Matches(Node node, bool principalAttribute) =>
            node is ProcessingInstruction instruction && (Target is null || instruction.Target == Target);
    }

    private static bool AsciiEqualsIgnoreCase(string a, string b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (int i = 0; i < a.Length; i++)
        {
            if (ToAsciiLower(a[i]) != ToAsciiLower(b[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static char ToAsciiLower(char c) => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
}
