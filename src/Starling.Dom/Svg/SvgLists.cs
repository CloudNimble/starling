// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Svg;

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/types.html#ListInterfaces">SVG 2 §4.5.4</see>
/// list interfaces whose items are objects: a list that reflects an attribute.
/// An item belongs to at most one list; a list copies an item that is not
/// detached before taking it.
/// </summary>
/// <typeparam name="TItem">The item object, such as <see cref="SvgNumber"/>.</typeparam>
/// <typeparam name="TValue">The value that an item holds.</typeparam>
public abstract class SvgList<TItem, TValue> : SvgReflectedAttribute
    where TItem : class
{
    private readonly List<TItem> _items = [];

    protected SvgList(SvgElement element, string name, bool readOnly) : base(element, name)
    {
        IsReadOnly = readOnly;
    }

    /// <summary>True for a list reflected through <c>animVal</c>.</summary>
    protected bool IsReadOnly { get; }

    /// <summary>The count, held in the 32 bits of an IDL <c>unsigned long</c>.</summary>
    public int Length => _items.Count;

    public int NumberOfItems => _items.Count;

    public void Clear()
    {
        ThrowIfReadOnly();
        DetachAll();
        Reserialize();
    }

    public TItem Initialize(TItem newItem)
    {
        ThrowIfReadOnly();
        DetachAll();
        newItem = Adopt(newItem);
        _items.Add(newItem);
        Reserialize();
        return newItem;
    }

    /// <summary>The item at <paramref name="index"/>; IndexSizeError when the
    /// index, read as unsigned, is not below the length.</summary>
    public TItem GetItem(int index)
    {
        RequireIndex(index);
        return _items[index];
    }

    public TItem InsertItemBefore(TItem newItem, int index)
    {
        ThrowIfReadOnly();
        newItem = Adopt(newItem);
        _items.Insert((uint)index > (uint)_items.Count ? _items.Count : index, newItem);
        Reserialize();
        return newItem;
    }

    public TItem ReplaceItem(TItem newItem, int index)
    {
        ThrowIfReadOnly();
        RequireIndex(index);
        newItem = Adopt(newItem);
        Detach(_items[index]);
        _items[index] = newItem;
        Reserialize();
        return newItem;
    }

    public TItem RemoveItem(int index)
    {
        ThrowIfReadOnly();
        RequireIndex(index);
        var item = _items[index];
        Detach(item);
        _items.RemoveAt(index);
        Reserialize();
        return item;
    }

    public TItem AppendItem(TItem newItem)
    {
        ThrowIfReadOnly();
        newItem = Adopt(newItem);
        _items.Add(newItem);
        Reserialize();
        return newItem;
    }

    /// <summary>The items in order, for code that reads the whole list.</summary>
    protected IReadOnlyList<TItem> Items => _items;

    /// <summary>The values of the attribute text, or null when the text is
    /// absent or invalid, which is the empty initial value.</summary>
    protected abstract List<TValue>? Parse(string? text);

    /// <summary>A new item with <paramref name="value"/>, attached to this list.</summary>
    protected abstract TItem CreateItem(TValue value);

    protected abstract void SetValue(TItem item, TValue value);

    protected abstract bool IsDetached(TItem item);

    /// <summary>A new detached item with the value of <paramref name="item"/>.</summary>
    protected abstract TItem Copy(TItem item);

    protected abstract void Attach(TItem item);

    protected abstract void Detach(TItem item);

    protected abstract string Serialize(TItem item);

    /// <summary>SVG 2 §4.5.4 "synchronize": items past the new length are
    /// detached, the others keep their identity and take the new values.</summary>
    protected override void Synchronize(string? text)
    {
        var values = Parse(text) ?? [];
        while (_items.Count > values.Count)
        {
            Detach(_items[^1]);
            _items.RemoveAt(_items.Count - 1);
        }

        for (int i = 0; i < values.Count; i++)
        {
            if (i < _items.Count)
            {
                SetValue(_items[i], values[i]);
            }
            else
            {
                _items.Add(CreateItem(values[i]));
            }
        }
    }

    public override void Reserialize()
    {
        var parts = new string[_items.Count];
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = Serialize(_items[i]);
        }

        Write(string.Join(' ', parts));
    }

    private TItem Adopt(TItem item)
    {
        if (!IsDetached(item))
        {
            item = Copy(item);
        }

        Attach(item);
        return item;
    }

    private void DetachAll()
    {
        foreach (var item in _items)
        {
            Detach(item);
        }

        _items.Clear();
    }

    private void RequireIndex(int index)
    {
        if ((uint)index >= (uint)_items.Count)
        {
            throw DomException.Create("IndexSizeError", $"The index {(uint)index} is not below the list length {_items.Count}.");
        }
    }

    private void ThrowIfReadOnly()
    {
        if (IsReadOnly)
        {
            throw DomException.Create("NoModificationAllowedError", "The list is read only.");
        }
    }
}

/// <summary><see href="https://svgwg.org/svg2-draft/types.html#InterfaceSVGNumberList">SVG 2 §4.5.5</see>
/// <c>SVGNumberList</c>.</summary>
public sealed class SvgNumberList : SvgList<SvgNumber, float>
{
    internal SvgNumberList(SvgElement element, string name, bool readOnly) : base(element, name, readOnly) => Observe();

    protected override List<float>? Parse(string? text) => SvgValueParser.ParseNumberList(text);

    protected override SvgNumber CreateItem(float value) => new(value, this, IsReadOnly);

    protected override void SetValue(SvgNumber item, float value) => item.Current = value;

    protected override bool IsDetached(SvgNumber item) => item.IsDetached;

    protected override SvgNumber Copy(SvgNumber item) => item.Copy();

    protected override void Attach(SvgNumber item) => item.Attach(this, IsReadOnly);

    protected override void Detach(SvgNumber item) => item.Detach();

    protected override string Serialize(SvgNumber item) => SvgValueParser.FormatNumber(item.Current);
}

/// <summary><see href="https://svgwg.org/svg2-draft/types.html#InterfaceSVGLengthList">SVG 2 §4.5.6</see>
/// <c>SVGLengthList</c>.</summary>
public sealed class SvgLengthList : SvgList<SvgLength, SvgLengthValue>
{
    private readonly SvgLengthDirection _direction;

    internal SvgLengthList(SvgElement element, string name, SvgLengthDirection direction, bool readOnly)
        : base(element, name, readOnly)
    {
        _direction = direction;
        Observe();
    }

    protected override List<SvgLengthValue>? Parse(string? text) => SvgValueParser.ParseLengthList(text);

    protected override SvgLength CreateItem(SvgLengthValue value) => new(value, this, _direction, IsReadOnly);

    protected override void SetValue(SvgLength item, SvgLengthValue value) => item.Current = value;

    protected override bool IsDetached(SvgLength item) => item.IsDetached;

    protected override SvgLength Copy(SvgLength item) => item.Copy();

    protected override void Attach(SvgLength item) => item.Attach(this, _direction, IsReadOnly);

    protected override void Detach(SvgLength item) => item.Detach();

    protected override string Serialize(SvgLength item) => item.Current.Serialize();
}

/// <summary><see href="https://svgwg.org/svg2-draft/types.html#InterfaceSVGStringList">SVG 2 §4.5.7</see>
/// <c>SVGStringList</c>: the words of an attribute, separated by whitespace
/// or commas.</summary>
public sealed class SvgStringList : SvgReflectedAttribute
{
    private readonly List<string> _items = [];

    internal SvgStringList(SvgElement element, string name) : base(element, name) => Observe();

    public int Length => _items.Count;

    public int NumberOfItems => _items.Count;

    public void Clear()
    {
        _items.Clear();
        Reserialize();
    }

    public string Initialize(string newItem)
    {
        _items.Clear();
        _items.Add(newItem);
        Reserialize();
        return newItem;
    }

    public string GetItem(int index)
    {
        RequireIndex(index);
        return _items[index];
    }

    public string InsertItemBefore(string newItem, int index)
    {
        _items.Insert((uint)index > (uint)_items.Count ? _items.Count : index, newItem);
        Reserialize();
        return newItem;
    }

    public string ReplaceItem(string newItem, int index)
    {
        RequireIndex(index);
        _items[index] = newItem;
        Reserialize();
        return newItem;
    }

    public string RemoveItem(int index)
    {
        RequireIndex(index);
        var item = _items[index];
        _items.RemoveAt(index);
        Reserialize();
        return item;
    }

    public string AppendItem(string newItem)
    {
        _items.Add(newItem);
        Reserialize();
        return newItem;
    }

    protected override void Synchronize(string? text)
    {
        _items.Clear();
        if (text is null)
        {
            return;
        }

        _items.AddRange(text.Split([' ', '\t', '\n', '\r', '\f', ','], StringSplitOptions.RemoveEmptyEntries));
    }

    public override void Reserialize() => Write(string.Join(' ', _items));

    private void RequireIndex(int index)
    {
        if ((uint)index >= (uint)_items.Count)
        {
            throw DomException.Create("IndexSizeError", $"The index {(uint)index} is not below the list length {_items.Count}.");
        }
    }
}

/// <summary><c>SVGAnimatedNumberList</c>.</summary>
public sealed class SvgAnimatedNumberList
{
    internal SvgAnimatedNumberList(SvgElement element, string name)
    {
        BaseVal = new SvgNumberList(element, name, readOnly: false);
        AnimVal = new SvgNumberList(element, name, readOnly: true);
    }

    public SvgNumberList BaseVal { get; }

    public SvgNumberList AnimVal { get; }
}

/// <summary><c>SVGAnimatedLengthList</c>.</summary>
public sealed class SvgAnimatedLengthList
{
    internal SvgAnimatedLengthList(SvgElement element, string name, SvgLengthDirection direction)
    {
        BaseVal = new SvgLengthList(element, name, direction, readOnly: false);
        AnimVal = new SvgLengthList(element, name, direction, readOnly: true);
    }

    public SvgLengthList BaseVal { get; }

    public SvgLengthList AnimVal { get; }
}
