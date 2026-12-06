// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>HTML §6.8 editing hosts and editable nodes, from the <c>contenteditable</c>
/// attribute and the document's design mode.</summary>
public static class EditingHost
{
    /// <summary>HTML §6.8.1: an HTML element whose <c>contenteditable</c> state is true or
    /// plaintext-only, or the document element of a document in design mode.</summary>
    public static bool IsEditingHost(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Namespace != Element.HtmlNamespace)
        {
            return false;
        }

        if (element.ParentNode is Document { DesignModeEnabled: true })
        {
            return true;
        }

        return HtmlElementAttributes.ContentEditable(element) is "true" or "plaintext-only";
    }

    /// <summary>HTML §6.8.1: true when <paramref name="node"/> is inside an editing host, is
    /// not itself one, and no <c>contenteditable=false</c> element lies between them.</summary>
    public static bool IsEditable(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is Element element)
        {
            if (IsEditingHost(element) || HtmlElementAttributes.ContentEditable(element) == "false")
            {
                return false;
            }

            if (element.Namespace is not (Element.HtmlNamespace or SvgNamespace or MathMLNamespace))
            {
                return false;
            }
        }
        else if (node is not CharacterData || node.ParentNode is not Element { Namespace: Element.HtmlNamespace })
        {
            return false;
        }

        return node.ParentNode is Element parent && (IsEditingHost(parent) || IsEditable(parent));
    }

    /// <summary>True for an editing host or an editable element: the <c>isContentEditable</c>
    /// answer and the <c>:read-write</c> rule for elements other than text controls.</summary>
    public static bool IsContentEditable(Element element) => IsEditingHost(element) || IsEditable(element);

    /// <summary>HTML §6.8.1 "editing host of": <paramref name="node"/> itself when it is an
    /// editing host, the nearest ancestor editing host when it is editable, else null.</summary>
    public static Element? Of(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node is Element element && IsEditingHost(element))
        {
            return element;
        }

        if (!IsEditable(node))
        {
            return null;
        }

        for (var parent = node.ParentNode; parent is not null; parent = parent.ParentNode)
        {
            if (parent is Element candidate && IsEditingHost(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>True when <paramref name="host"/> accepts only plain text.</summary>
    public static bool IsPlaintextOnly(Element host) =>
        HtmlElementAttributes.ContentEditable(host) == "plaintext-only";

    /// <summary>The editing host that receives keyboard input: the host of the selection's focus
    /// when it lies in the focused element's editing host, or in any host while the document is in
    /// design mode and nothing else has focus. Null when input goes elsewhere.</summary>
    public static Element? ForInput(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var selection = document.Selection;
        var focusHost = selection.FocusNode is { } focus && focus.IsConnectedToDocument ? Of(focus) : null;
        if (document.FocusedElement is { } focused)
        {
            // A form control inside a host handles its own keys.
            if (focused.Namespace == Element.HtmlNamespace && focused.LocalName is "input" or "textarea" or "select" or "button")
            {
                return null;
            }

            var focusedHost = Of(focused);
            if (focusedHost is null)
            {
                return document.DesignModeEnabled && focused is { LocalName: "body" or "html" } ? focusHost : null;
            }

            return ReferenceEquals(focusHost, focusedHost) ? focusHost : null;
        }

        return document.DesignModeEnabled ? focusHost : null;
    }

    /// <summary>HTML §6.6.4 focusing steps for an editing host: when the selection does not
    /// already lie inside <paramref name="element"/>'s editing host, collapse it to the host's
    /// first caret position.</summary>
    public static void PlaceCaretOnFocus(Element element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!IsEditingHost(element) || element.OwnerDocument is not { } document)
        {
            return;
        }

        var selection = document.Selection;
        if (selection.FocusNode is { } focus && ReferenceEquals(Of(focus), element))
        {
            return;
        }

        var start = CaretMap.For(element).Start;
        selection.Collapse(start.Node, start.Offset);
    }

    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string MathMLNamespace = "http://www.w3.org/1998/Math/MathML";
}
