// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;

namespace Starling.Css.Cssom;

/// <summary>
/// The <c>adoptedStyleSheets</c> of the DocumentOrShadowRoot mixin (CSSOM §6.1.4)
/// for any root node: a <see cref="Document"/> now, and a shadow root later. The
/// cascade applies a root's adopted sheets after its other author sheets.
/// </summary>
public static class DocumentOrShadowRoot
{
    private static readonly ConditionalWeakTable<Node, List<CssomStyleSheet>> Adopted = new();

    public static IReadOnlyList<CssomStyleSheet> GetAdoptedStyleSheets(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Adopted.TryGetValue(root, out var sheets) ? sheets : [];
    }

    /// <summary>Replaces the adopted sheets of <paramref name="root"/>. Throws
    /// NotAllowedError, and changes nothing, when a sheet was not constructed or
    /// was constructed for another document.</summary>
    public static void SetAdoptedStyleSheets(Node root, IReadOnlyList<CssomStyleSheet> sheets)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sheets);
        var document = root.OwnerDocument;
        foreach (var sheet in sheets)
        {
            if (sheet.ConstructorDocument is null || !ReferenceEquals(sheet.ConstructorDocument, document))
            {
                throw DomException.Create("NotAllowedError",
                    "Only a style sheet constructed for this document can be adopted.");
            }
        }

        var list = Adopted.GetOrCreateValue(root);
        if (list.SequenceEqual(sheets))
        {
            return;
        }

        foreach (var sheet in list)
        {
            sheet.RemoveAdopter(root);
        }

        list.Clear();
        list.AddRange(sheets);
        foreach (var sheet in list)
        {
            sheet.AddAdopter(root);
        }

        document?.NotifyStyleSheetsChanged();
    }
}
