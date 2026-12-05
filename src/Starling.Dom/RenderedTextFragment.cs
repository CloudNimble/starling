// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>The <c>innerText</c> and <c>outerText</c> setters of HTML §3.2.7. The
/// getters need computed style and live with the layout host.</summary>
public static class RenderedTextFragment
{
    extension(Element element)
    {
        /// <summary>Replaces the children with the rendered text fragment of
        /// <paramref name="value"/>: text runs and one <c>br</c> per line break.</summary>
        public void SetInnerText(string value)
        {
            using var reactions = new CustomElementReactionScope(element);
            element.ReplaceChildren(Create(element, value));
        }

        /// <summary>Replaces the element itself with the rendered text fragment of
        /// <paramref name="value"/> and merges the text at both seams.</summary>
        /// <exception cref="DomException">NoModificationAllowedError when the element has no parent.</exception>
        public void SetOuterText(string value)
        {
            var parent = element.ParentNode
                ?? throw DomException.Create("NoModificationAllowedError", "outerText cannot be set on an element without a parent.");

            using var reactions = new CustomElementReactionScope(parent);
            var next = element.NextSibling;
            var previous = element.PreviousSibling;
            var nodes = Create(element, value);
            if (nodes.Count == 0)
            {
                nodes.Add(NewText(element, string.Empty));
            }

            var fragment = element.OwnerDocument is { } document ? document.CreateDocumentFragment() : new DocumentFragment();
            foreach (var node in nodes)
            {
                fragment.AppendChild(node);
            }

            parent.ReplaceChild(fragment, element);
            if (next?.PreviousSibling is { } beforeNext && IsText(beforeNext))
            {
                MergeWithNext((CharacterData)beforeNext);
            }

            if (previous is not null && IsText(previous))
            {
                MergeWithNext((CharacterData)previous);
            }
        }
    }

    private static List<Node> Create(Element element, string input)
    {
        var nodes = new List<Node>();
        var position = 0;
        while (position < input.Length)
        {
            var end = input.AsSpan(position).IndexOfAny('\n', '\r');
            end = end < 0 ? input.Length : position + end;
            if (end > position)
            {
                nodes.Add(NewText(element, input[position..end]));
            }

            position = end;
            while (position < input.Length && input[position] is '\n' or '\r')
            {
                if (input[position] == '\r' && position + 1 < input.Length && input[position + 1] == '\n')
                {
                    position++;
                }

                position++;
                nodes.Add(element.OwnerDocument is { } document ? document.CreateElement("br", Element.HtmlNamespace) : new Element("br", Element.HtmlNamespace));
            }
        }

        return nodes;
    }

    private static Text NewText(Element element, string data) =>
        element.OwnerDocument is { } document ? document.CreateTextNode(data) : new Text(data);

    private static bool IsText(Node node) => node is Text or CData;

    private static void MergeWithNext(CharacterData node)
    {
        if (node.NextSibling is not { } next || !IsText(next))
        {
            return;
        }

        node.ReplaceData((uint)node.Data.Length, 0, ((CharacterData)next).Data);
        next.RemoveFromParent();
    }
}
