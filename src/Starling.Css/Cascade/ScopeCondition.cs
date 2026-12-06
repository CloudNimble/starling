// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Selectors;
using Starling.Dom;

namespace Starling.Css.Cascade;

/// <summary>The scoping roots and limits of one <c>@scope</c> rule (CSS
/// Cascade 6 §2.5).</summary>
/// <param name="Start">The <c>&lt;scope-start&gt;</c> selectors; null for the
/// implicit root, the parent of <paramref name="Owner"/>.</param>
/// <param name="End">The <c>&lt;scope-end&gt;</c> selectors, whose matches
/// and their descendants are outside the scope; null for no limit.</param>
/// <param name="Parent">The <c>@scope</c> the rule is nested in, whose scope
/// holds each of this rule's roots; null at the top level.</param>
/// <param name="Owner">The element that owns the rule's sheet, or null.</param>
internal sealed record ScopeCondition(SelectorList? Start, SelectorList? End, ScopeCondition? Parent, Element? Owner)
{
    /// <summary>Whether <paramref name="element"/> is a scoping root.</summary>
    public bool IsRoot(Element element, SelectorMatchContext context)
    {
        if (Start is null)
        {
            return ReferenceEquals(element, ImplicitRoot(element));
        }

        if (Parent is null)
        {
            return SelectorMatcher.Matches(Start, element, context);
        }

        for (Element? outer = element; outer is not null; outer = StyleEngine.ScopeParent(outer, context))
        {
            if (Parent.IsRoot(outer, context) && Parent.InScope(element, outer, context)
                && SelectorMatcher.Matches(Start, element, context.WithScope(outer)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether no scoping limit of <paramref name="root"/> is
    /// <paramref name="element"/> or one of its ancestors below the root.</summary>
    public bool InScope(Element element, Element root, SelectorMatchContext context)
    {
        if (End is null)
        {
            return true;
        }

        var limitContext = context.WithScope(root);
        for (Element? current = element; current is not null && !ReferenceEquals(current, root);
             current = StyleEngine.ScopeParent(current, context))
        {
            if (SelectorMatcher.Matches(End, current, limitContext))
            {
                return false;
            }
        }

        return true;
    }

    // The owner's parent element, or the host when the owner's parent is a
    // shadow root; without either, the root element.
    private Element? ImplicitRoot(Element element) => Owner?.ParentNode switch
    {
        Element parent => parent,
        ShadowRoot root => root.Host,
        _ => element.OwnerDocument?.DocumentElement,
    };
}
