namespace Starling.Paint.DisplayList;

/// <summary>An ordered, flat list of paint operations.</summary>
public sealed class DisplayList
{
    private readonly List<DisplayItem> _items = [];

    public IReadOnlyList<DisplayItem> Items => _items;

    public void Add(DisplayItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
    }

    /// <summary>Removes the items added after the first <paramref name="count"/>.</summary>
    internal void TruncateTo(int count) => _items.RemoveRange(count, _items.Count - count);
}
