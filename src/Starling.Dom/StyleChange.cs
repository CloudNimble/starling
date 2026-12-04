// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>One change to the connected tree that
/// <see cref="Document.TryDrainStyleChanges"/> reports. The cases are closed:
/// any other change to an input of a computed style marks the log
/// incomplete.</summary>
public abstract record StyleChange
{
    private protected StyleChange()
    {
    }
}

/// <summary>The element's <c>style</c> attribute changed.</summary>
public sealed record InlineStyleChange(Element Element) : StyleChange;

/// <summary>The element's <c>class</c>, <c>data-*</c> or <c>aria-*</c>
/// attribute changed. <paramref name="OldValue"/> is null when the attribute
/// was absent.</summary>
public sealed record AttributeChange(Element Element, string Name, string? OldValue) : StyleChange;

/// <summary><paramref name="Child"/> was inserted into <paramref name="Parent"/>.
/// It may have moved or left again since.</summary>
public sealed record ChildInsertedChange(Node Parent, Node Child) : StyleChange;

/// <summary><paramref name="Child"/> was removed from <paramref name="Parent"/>.
/// Its subtree is as it was at the removal unless it was inserted again.</summary>
public sealed record ChildRemovedChange(Node Parent, Node Child) : StyleChange;

/// <summary>The text node's data changed. <paramref name="WasEmpty"/> tells
/// whether the data was empty before the change.</summary>
public sealed record TextChange(Text Text, bool WasEmpty) : StyleChange;
