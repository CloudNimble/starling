// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Net;

namespace Starling.Js.Hosting;

/// <summary>An item of a drag data store: a string with its format, or a file.</summary>
public abstract record DragDataItem
{
    private DragDataItem()
    {
    }

    /// <summary>The type string. Always ASCII lowercase.</summary>
    public abstract string Type { get; }

    public sealed record Text(string Format, string Data) : DragDataItem
    {
        public override string Type => Format;
    }

    public sealed record FileData(WebFile File) : DragDataItem
    {
        public override string Type => File.Type.AsciiLowercase();
    }
}

internal static class AsciiCase
{
    /// <summary>Infra "ASCII lowercase": other characters stay as they are.</summary>
    public static string AsciiLowercase(this string value) =>
        string.Create(value.Length, value, static (span, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                char ch = source[i];
                span[i] = ch is >= 'A' and <= 'Z' ? (char)(ch + 32) : ch;
            }
        });
}

/// <summary>The image and hot spot that <c>setDragImage</c> recorded.</summary>
public sealed record DragImage(Element Image, int X, int Y);

/// <summary>HTML drag data store mode. A store that script creates is read/write.</summary>
public enum DataTransferMode
{
    /// <summary>Items may be read and changed.</summary>
    ReadWrite = 0,

    /// <summary>Items may be read, not changed: a paste event's store.</summary>
    ReadOnly = 1,

    /// <summary>The store has no associated data any more: its event has finished dispatching. Reads
    /// find nothing and changes do nothing.</summary>
    Disabled = 2,
}

/// <summary>HTML <c>DataTransfer</c> (<see href="https://html.spec.whatwg.org/multipage/dnd.html#the-datatransfer-interface"/>)
/// over its drag data store. Starling runs no drag-and-drop operation of its own. A clipboard event's
/// store is read/write for copy and cut, and read-only for paste, until the event finishes
/// dispatching.</summary>
public sealed class DataTransfer
{
    private static readonly string[] DropEffects = ["none", "copy", "link", "move"];
    private static readonly string[] EffectsAllowed = ["none", "copy", "copyLink", "copyMove", "link", "linkMove", "move", "all", "uninitialized"];

    private readonly List<DataTransferItem> _items = [];

    public DataTransfer()
    {
        Items = new DataTransferItemList(this);
        Files = WebFileList.Live(FileEntries);
    }

    /// <summary>A read-only store that holds <paramref name="items"/>, as a paste event carries.</summary>
    public static DataTransfer ReadOnly(IEnumerable<(string Format, string Data)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var transfer = new DataTransfer();
        foreach (var (format, data) in items)
        {
            transfer.Append(new DragDataItem.Text(format, data));
        }

        transfer.Mode = DataTransferMode.ReadOnly;
        return transfer;
    }

    public DataTransferMode Mode { get; private set; }

    /// <summary>Ends access to the store once its event has dispatched.</summary>
    public void Disable() => Mode = DataTransferMode.Disabled;

    /// <summary>The string items, in order, while the store is not disabled.</summary>
    public IReadOnlyList<(string Format, string Data)> TextItems()
    {
        var texts = new List<(string, string)>();
        if (Mode == DataTransferMode.Disabled)
        {
            return texts;
        }

        foreach (var item in _items)
        {
            if (item.Data is DragDataItem.Text text)
            {
                texts.Add((text.Format, text.Data));
            }
        }

        return texts;
    }

    internal bool IsWritable => Mode == DataTransferMode.ReadWrite;

    /// <summary>On setting, values other than none, copy, link and move are ignored.</summary>
    public string DropEffect
    {
        get;
        set
        {
            if (Array.IndexOf(DropEffects, value) >= 0)
            {
                field = value;
            }
        }
    } = "none";

    /// <summary>On setting, values outside the HTML list are ignored.</summary>
    public string EffectAllowed
    {
        get;
        set
        {
            if (Array.IndexOf(EffectsAllowed, value) >= 0)
            {
                field = value;
            }
        }
    } = "none";

    public DataTransferItemList Items { get; }

    /// <summary>A live list of the store's files.</summary>
    public WebFileList Files { get; }

    /// <summary>Counts changes to the item list, so that a caller can keep
    /// one <c>types</c> array until the list changes.</summary>
    public int Version { get; private set; }

    public DragImage? DragImage { get; private set; }

    internal IReadOnlyList<DataTransferItem> ItemList => _items;

    /// <summary>The formats of the string items in order, then <c>Files</c>
    /// when there is a file.</summary>
    public IReadOnlyList<string> Types
    {
        get
        {
            var types = new List<string>();
            if (Mode == DataTransferMode.Disabled)
            {
                return types;
            }

            bool hasFile = false;
            foreach (var item in _items)
            {
                if (item.Data is DragDataItem.Text text)
                {
                    types.Add(text.Format);
                }
                else
                {
                    hasFile = true;
                }
            }

            if (hasFile)
            {
                types.Add("Files");
            }

            return types;
        }
    }

    public string GetData(string format)
    {
        ArgumentNullException.ThrowIfNull(format);
        format = format.AsciiLowercase();
        bool convertToUrl = false;
        if (format == "text")
        {
            format = "text/plain";
        }
        else if (format == "url")
        {
            format = "text/uri-list";
            convertToUrl = true;
        }

        if (Mode == DataTransferMode.Disabled || FindText(format) is not { } item)
        {
            return "";
        }

        return convertToUrl ? FirstUrl(((DragDataItem.Text)item.Data!).Data) : ((DragDataItem.Text)item.Data!).Data;
    }

    public void SetData(string format, string data)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(data);
        if (!IsWritable)
        {
            return;
        }

        format = NormalizeFormat(format);
        if (FindText(format) is { } existing)
        {
            RemoveAt(_items.IndexOf(existing));
        }

        Append(new DragDataItem.Text(format, data));
    }

    /// <summary>With no format, removes every string item. Files stay.</summary>
    public void ClearData(string? format)
    {
        if (!IsWritable)
        {
            return;
        }

        if (format is null)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (_items[i].Data is DragDataItem.Text)
                {
                    RemoveAt(i);
                }
            }

            return;
        }

        if (FindText(NormalizeFormat(format)) is { } item)
        {
            RemoveAt(_items.IndexOf(item));
        }
    }

    public void SetDragImage(Element image, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(image);
        DragImage = new DragImage(image, x, y);
    }

    internal DataTransferItem Append(DragDataItem data)
    {
        var item = new DataTransferItem(this, data);
        _items.Add(item);
        Version++;
        return item;
    }

    internal void RemoveAt(int index)
    {
        _items[index].Detach();
        _items.RemoveAt(index);
        Version++;
    }

    internal DataTransferItem? FindText(string format)
    {
        foreach (var item in _items)
        {
            if (item.Data is DragDataItem.Text text && text.Format == format)
            {
                return item;
            }
        }

        return null;
    }

    private List<WebFile> FileEntries()
    {
        var files = new List<WebFile>();
        foreach (var item in _items)
        {
            if (item.Data is DragDataItem.FileData file)
            {
                files.Add(file.File);
            }
        }

        return files;
    }

    private static string NormalizeFormat(string format)
    {
        format = format.AsciiLowercase();
        return format switch
        {
            "text" => "text/plain",
            "url" => "text/uri-list",
            _ => format,
        };
    }

    // HTML getData with convert-to-URL: the first URL of a text/uri-list,
    // skipping comment lines that start with '#'.
    private static string FirstUrl(string uriList)
    {
        foreach (var line in uriList.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Length > 0 && trimmed[0] != '#')
            {
                return trimmed;
            }
        }

        return "";
    }
}

/// <summary>HTML <c>DragEvent</c>.</summary>
public sealed class DragEvent(string type, Starling.Dom.Events.EventInit init) : Starling.Dom.Events.MouseEvent(type, init)
{
    public DataTransfer? DataTransfer { get; init; }
}

/// <summary>HTML <c>DataTransferItemList</c>.</summary>
public sealed class DataTransferItemList
{
    private readonly DataTransfer _owner;

    internal DataTransferItemList(DataTransfer owner)
    {
        _owner = owner;
    }

    /// <summary>0 once the store is disabled.</summary>
    public int Length => _owner.Mode == DataTransferMode.Disabled ? 0 : _owner.ItemList.Count;

    /// <summary>The item at <paramref name="index"/>, the same object each time.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is not below <see cref="Length"/>.</exception>
    public DataTransferItem ItemAt(int index) => _owner.ItemList[index];

    /// <summary>Adds a string item. The type is ASCII lowercased.</summary>
    /// <exception cref="DomException">NotSupportedError when a string item of that type exists.</exception>
    public DataTransferItem? Add(string data, string type)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(type);
        if (!_owner.IsWritable)
        {
            return null;
        }

        type = type.AsciiLowercase();
        if (_owner.FindText(type) is not null)
        {
            throw DomException.Create("NotSupportedError", $"The list already has a string item of type '{type}'.");
        }

        return _owner.Append(new DragDataItem.Text(type, data));
    }

    public DataTransferItem? Add(WebFile data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!_owner.IsWritable)
        {
            return null;
        }

        return _owner.Append(new DragDataItem.FileData(data));
    }

    /// <summary>Ignores an index past the end.</summary>
    public void Remove(int index)
    {
        if (!_owner.IsWritable)
        {
            throw DomException.Create("InvalidStateError", "The data store is not in read/write mode.");
        }

        if ((uint)index < (uint)_owner.ItemList.Count)
        {
            _owner.RemoveAt(index);
        }
    }

    public void Clear()
    {
        if (!_owner.IsWritable)
        {
            return;
        }

        for (int i = _owner.ItemList.Count - 1; i >= 0; i--)
        {
            _owner.RemoveAt(i);
        }
    }
}

/// <summary>HTML <c>DataTransferItem</c>. Once removed from its list, it has
/// no data: <see cref="Kind"/> and <see cref="Type"/> are empty.</summary>
public sealed class DataTransferItem
{
    internal DataTransferItem(DataTransfer owner, DragDataItem data)
    {
        Owner = owner;
        Data = data;
    }

    public DataTransfer Owner { get; }

    /// <summary>Null once the item is removed from its list.</summary>
    public DragDataItem? Data { get; private set; }

    public string Kind => Data switch
    {
        DragDataItem.Text => "string",
        DragDataItem.FileData => "file",
        _ => "",
    };

    public string Type => Data?.Type ?? "";

    /// <summary>The string that <c>getAsString</c> delivers, or null for a file or a removed item.</summary>
    public string? StringData => (Data as DragDataItem.Text)?.Data;

    public WebFile? GetAsFile() => (Data as DragDataItem.FileData)?.File;

    internal void Detach() => Data = null;
}
