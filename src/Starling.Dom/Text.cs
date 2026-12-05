using System.Text;

namespace Starling.Dom;

public abstract class CharacterData : Node
{
    // Appends to long data go to a builder, so a parser that appends many
    // small chunks to one node costs linear time. _data caches the builder's
    // contents and is null after an append until something reads it.
    private const int BuilderThreshold = 256;
    private string? _data;
    private StringBuilder? _appended;

    protected CharacterData(string data)
    {
        _data = data;
    }

    private string Current => _data ??= _appended!.ToString();

    private int CurrentLength => _data?.Length ?? _appended!.Length;

    /// <summary>Setting replaces all of the data, so live range boundaries in
    /// this node move to offset 0 even when the value is unchanged.
    /// <a href="https://dom.spec.whatwg.org/#dom-characterdata-data">DOM §4.10</a></summary>
    public string Data
    {
        get => Current;
        set => ReplaceDataCore(0, CurrentLength, value ?? string.Empty);
    }

    public override string? NodeValue
    {
        get => Data;
        set => Data = value ?? string.Empty;
    }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string TextContent
    {
        get => Data;
        set => Data = value ?? string.Empty;
    }

    /// <summary>The number of UTF-16 code units in the data.
    /// <a href="https://dom.spec.whatwg.org/#dom-characterdata-length">DOM §4.10</a></summary>
    public int Length => CurrentLength;

    /// <summary>
    /// <a href="https://dom.spec.whatwg.org/#concept-cd-substring">Substring data</a>:
    /// returns count code units starting at offset, clamped to the end. Throws
    /// IndexSizeError when offset is past the end.
    /// </summary>
    public string SubstringData(uint offset, uint count)
    {
        var length = CurrentLength;
        if (offset > (uint)length)
        {
            throw DomException.Create("IndexSizeError",
                $"substringData: offset {offset} is past the data length {length}.");
        }

        uint available = (uint)length - offset;
        uint take = count > available ? available : count;
        return Current.Substring((int)offset, (int)take);
    }

    /// <summary>Append data to the end. <a href="https://dom.spec.whatwg.org/#dom-characterdata-appenddata">DOM §4.10</a></summary>
    public void AppendData(string data) => ReplaceData((uint)CurrentLength, 0, data);

    /// <summary>Insert data at offset. Throws IndexSizeError when offset is past the end.</summary>
    public void InsertData(uint offset, string data) => ReplaceData(offset, 0, data);

    /// <summary>Delete count code units at offset, clamped to the end. Throws IndexSizeError when offset is past the end.</summary>
    public void DeleteData(uint offset, uint count) => ReplaceData(offset, count, string.Empty);

    /// <summary>
    /// <a href="https://dom.spec.whatwg.org/#concept-cd-replace">Replace data</a>:
    /// the primitive the other mutators defer to. Removes count code units at
    /// offset (clamped to the end) and inserts data there. Throws IndexSizeError
    /// when offset is past the end. Live range boundaries in this node follow
    /// the edit.
    /// </summary>
    public void ReplaceData(uint offset, uint count, string data)
    {
        var length = CurrentLength;
        if (offset > (uint)length)
        {
            throw DomException.Create("IndexSizeError",
                $"replaceData: offset {offset} is past the data length {length}.");
        }

        uint available = (uint)length - offset;
        uint remove = count > available ? available : count;
        ReplaceDataCore((int)offset, (int)remove, data ?? string.Empty);
    }

    private void ReplaceDataCore(int offset, int count, string data)
    {
        var oldLength = CurrentLength;
        bool changed;
        Func<string> oldData;
        if (offset == oldLength && count == 0 && oldLength >= BuilderThreshold)
        {
            changed = data.Length > 0;
            if (changed)
            {
                _appended ??= new StringBuilder(_data);
                _appended.Append(data);
                _data = null;
            }

            var appended = _appended;
            oldData = changed ? () => appended!.ToString(0, oldLength) : () => Current;
        }
        else
        {
            var old = Current;
            _data = string.Concat(old.AsSpan(0, offset), data, old.AsSpan(offset + count));
            _appended = null;
            changed = !string.Equals(old, _data, StringComparison.Ordinal);
            oldData = () => old;
        }

        DomRange.OnReplaceData(this, offset, count, data.Length);

        // The mutation record is due even when the data is unchanged; layout is not.
        if (changed)
        {
            OwnerDocument?.NoteCharacterDataChange(this, oldLength);
            OnTreeMutated(affectsLayout: ParentNode is null || !NeverRenders(ParentNode));
            OwnerDocument?.RecordLayoutMutation(this, LayoutChangeKind.TextChanged);
            // HTML §4.2.6: a style element's sheet follows its child text.
            if (IsStyleElement(ParentNode) && IsConnectedToDocument)
            {
                OwnerDocument?.NotifyStyleSheetsChanged();
            }
        }

        OwnerDocument?.CharacterDataMutated?.Invoke(this, oldData);
    }
}

public class Text : CharacterData
{
    public Text(string data) : base(data)
    {
    }

    public override NodeKind Kind => NodeKind.Text;

    public override string NodeName => "#text";

    /// <summary>DOM §4.2.2.3 <c>assignedSlot</c>: the slot this text is
    /// assigned to, or null when there is none or its shadow root is closed.</summary>
    public Element? AssignedSlot => Element.FindOpenSlot(this);

    public override string ToString() => $"Text({Data.Length} chars)";

    /// <summary>
    /// The concatenated data of this node and its contiguous Text-node siblings,
    /// in tree order. <a href="https://dom.spec.whatwg.org/#dom-text-wholetext">DOM §4.11</a>
    /// </summary>
    public string WholeText
    {
        get
        {
            Node start = this;
            while (start.PreviousSibling is Text prev)
            {
                start = prev;
            }

            var sb = new System.Text.StringBuilder();
            for (Node? n = start; n is Text t; n = n.NextSibling)
            {
                sb.Append(t.Data);
            }

            return sb.ToString();
        }
    }

    /// <summary>
    /// Split this node at offset: the data after offset moves into a new Text node
    /// inserted as the next sibling, which is returned. Throws IndexSizeError when
    /// offset is past the end.
    /// <a href="https://dom.spec.whatwg.org/#dom-text-splittext">DOM §4.11</a>
    /// </summary>
    public Text SplitText(uint offset)
    {
        if (offset > (uint)Length)
        {
            throw DomException.Create("IndexSizeError",
                $"splitText: offset {offset} is past the data length {Length}.");
        }

        uint count = (uint)Length - offset;
        var newNode = new Text(SubstringData(offset, count)) { OwnerDocument = OwnerDocument };

        if (ParentNode is { } parent)
        {
            parent.InsertBefore(newNode, NextSibling);
            DomRange.OnSplitText(this, newNode, (int)offset);
        }

        DeleteData(offset, count);
        return newNode;
    }
}

public sealed class Comment : CharacterData
{
    public Comment(string data) : base(data)
    {
    }

    public override NodeKind Kind => NodeKind.Comment;

    public override string NodeName => "#comment";
}

/// <summary>A CDATASection, which is a Text node.
/// <a href="https://dom.spec.whatwg.org/#interface-cdatasection">DOM §4.12</a></summary>
public sealed class CData : Text
{
    public CData(string data) : base(data)
    {
    }

    public override NodeKind Kind => NodeKind.CDataSection;

    public override string NodeName => "#cdata-section";
}

public sealed class ProcessingInstruction : CharacterData
{
    public ProcessingInstruction(string target, string data) : base(data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        Target = target;
    }

    public string Target { get; }

    public override NodeKind Kind => NodeKind.ProcessingInstruction;

    public override string NodeName => Target;
}
