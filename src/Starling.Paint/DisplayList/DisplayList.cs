namespace Starling.Paint.DisplayList;

/// <summary>An ordered, flat list of paint operations.</summary>
public sealed class DisplayList
{
    private readonly List<DisplayItem> _items = [];

    public IReadOnlyList<DisplayItem> Items => _items;

    /// <summary>Set while a retained build measures one paint step: it collects the bounds of every
    /// item the step asks to add, culled or not.</summary>
    internal DisplayListBuilder.StepInk? Ink { get; set; }

    public void Add(DisplayItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
    }

    /// <summary>Inserts <paramref name="item"/> before the item at <paramref name="index"/>.</summary>
    internal void Insert(int index, DisplayItem item) => _items.Insert(index, item);

    /// <summary>Puts <paramref name="item"/> in place of the item at <paramref name="index"/>.</summary>
    internal void Replace(int index, DisplayItem item) => _items[index] = item;

    /// <summary>Removes the items added after the first <paramref name="count"/>.</summary>
    internal void TruncateTo(int count) => _items.RemoveRange(count, _items.Count - count);
}
