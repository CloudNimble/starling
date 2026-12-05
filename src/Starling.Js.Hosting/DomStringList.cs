// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

/// <summary>HTML DOMStringList: a fixed list of strings.</summary>
public sealed class DomStringList(IEnumerable<string> items)
{
    private readonly string[] _items = items.ToArray();

    /// <summary>HTML "creating a sorted name list": names in code unit order.</summary>
    public static DomStringList Sorted(IEnumerable<string> names) =>
        new(names.Order(StringComparer.Ordinal));

    public int Length => _items.Length;

    /// <summary>Null when <paramref name="index"/> is out of range.</summary>
    public string? Item(int index) => (uint)index < (uint)_items.Length ? _items[index] : null;

    public bool Contains(string value) => Array.IndexOf(_items, value) >= 0;
}
