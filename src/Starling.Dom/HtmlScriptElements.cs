// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>The script element's <c>src</c> attribute change step, which the host that runs scripts handles. It runs
/// whether script or the host set the attribute.</summary>
public static class HtmlScriptElements
{
    /// <summary>Runs <paramref name="srcSet"/> when a connected HTML script element of <paramref name="document"/> gets
    /// a <c>src</c> attribute, replacing any earlier handler.</summary>
    public static void AttachSrcSteps(Document document, Action<Element> srcSet)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(srcSet);
        document.ScriptSrcSet = srcSet;
    }

    /// <summary>Stops <paramref name="srcSet"/> handling <paramref name="document"/>'s scripts. A handler that has
    /// replaced it stays.</summary>
    public static void DetachSrcSteps(Document document, Action<Element> srcSet)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (ReferenceEquals(document.ScriptSrcSet, srcSet))
        {
            document.ScriptSrcSet = null;
        }
    }

    // [HTML] §4.12.1: a connected script whose src attribute is set is prepared.
    internal static void AttributeChanged(Element element, AttrNode attribute)
    {
        if (attribute.LocalName == "src" && element.LocalName == "script" && ReferenceEquals(attribute.OwnerElement, element)
            && element.IsConnected && element.OwnerDocument?.ScriptSrcSet is { } srcSet)
        {
            srcSet(element);
        }
    }
}
