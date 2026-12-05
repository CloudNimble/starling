// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>HTML "The DOMStringList interface": a fixed, ordered list of strings.</summary>
public sealed class DomStringList(IReadOnlyList<string> strings)
{
    public int Length => strings.Count;

    /// <summary>Null for an index at or past <see cref="Length"/>.</summary>
    public string? Item(int index) => (uint)index < (uint)strings.Count ? strings[index] : null;

    public bool Contains(string value) => strings.Contains(value, StringComparer.Ordinal);
}
