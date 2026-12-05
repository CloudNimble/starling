// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Encoding;
using Starling.Net;

namespace Starling.Js.Hosting;

/// <summary>Clipboard API <c>PresentationStyle</c>.</summary>
public enum PresentationStyle
{
    Unspecified = 0,
    Inline,
    Attachment,
}

/// <summary>A clipboard format: a MIME type, and whether it is a web custom
/// format, which script names with a <c>"web "</c> prefix.</summary>
public sealed record ClipboardFormat(MimeTypeRecord MimeType, bool IsCustom)
{
    private const string CustomPrefix = "web ";

    /// <summary>The format as script names it: the serialized MIME type, with
    /// the <c>"web "</c> prefix for a custom format.</summary>
    public string Name => (IsCustom ? CustomPrefix : "") + MimeType.Serialize();

    /// <summary>Clipboard API mandatory data types.</summary>
    public static IReadOnlyList<string> MandatoryTypes { get; } = ["text/plain", "text/html", "image/png"];

    /// <summary>Clipboard API optional data types, other than custom formats.</summary>
    public static IReadOnlyList<string> OptionalTypes { get; } = ["text/uri-list", "image/svg+xml"];

    /// <summary>Strips a <c>"web "</c> prefix and parses the MIME type; null when it does not parse.</summary>
    public static ClipboardFormat? Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        bool custom = name.StartsWith(CustomPrefix, StringComparison.Ordinal);
        return MimeTypeRecord.Parse(custom ? name[CustomPrefix.Length..] : name) is { } mime ? new ClipboardFormat(mime, custom) : null;
    }

    /// <summary><c>ClipboardItem.supports</c>: a mandatory or optional data type, or a custom format.</summary>
    public static bool Supports(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(CustomPrefix, StringComparison.Ordinal))
        {
            return MimeTypeRecord.Parse(name[CustomPrefix.Length..]) is not null;
        }

        return MandatoryTypes.Contains(name) || OptionalTypes.Contains(name);
    }

    /// <summary>Whether a write may put this format on the clipboard.</summary>
    public bool IsWritable => IsCustom || MandatoryTypes.Contains(MimeType.Essence) || OptionalTypes.Contains(MimeType.Essence);

    public bool Matches(ClipboardFormat other) =>
        IsCustom == other.IsCustom && MimeType.Serialize() == other.MimeType.Serialize();
}

/// <summary>One representation of a clipboard item.</summary>
public sealed record ClipboardRepresentation(ClipboardFormat Format, WebBlob Data);

/// <summary>One item on the clipboard.</summary>
public sealed record ClipboardEntry(IReadOnlyList<ClipboardRepresentation> Representations, PresentationStyle PresentationStyle);

/// <summary>The clipboard of one browsing session. It is never the
/// operating system clipboard. Windows and frames of the session share it.</summary>
public sealed class SessionClipboard
{
    private readonly Lock _lock = new();
    private IReadOnlyList<ClipboardEntry> _items = [];

    /// <summary>Changes on every write.</summary>
    public long ChangeCount { get; private set; }

    public IReadOnlyList<ClipboardEntry> Items
    {
        get
        {
            lock (_lock)
            {
                return _items;
            }
        }
    }

    public void Write(IReadOnlyList<ClipboardEntry> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        lock (_lock)
        {
            _items = [.. items];
            ChangeCount++;
        }
    }

    /// <summary><c>writeText</c>: one item with a UTF-8 <c>text/plain</c> representation.</summary>
    public void WriteText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var blob = new WebBlob(System.Text.Encoding.UTF8.GetBytes(text), "text/plain;charset=utf-8");
        var format = ClipboardFormat.Parse("text/plain")!;
        Write([new ClipboardEntry([new ClipboardRepresentation(format, blob)], PresentationStyle.Unspecified)]);
    }

    /// <summary><c>readText</c>: the first <c>text/plain</c> representation,
    /// UTF-8 decoded, or null when there is none.</summary>
    public string? ReadText()
    {
        foreach (var item in Items)
        {
            foreach (var representation in item.Representations)
            {
                if (!representation.Format.IsCustom && representation.Format.MimeType.Essence == "text/plain")
                {
                    return WhatwgDecoder.Utf8Decode(representation.Data.Bytes.Span);
                }
            }
        }

        return null;
    }
}

/// <summary>The <c>navigator.clipboard</c> of one window. Reads and writes
/// need transient activation: Starling shows no permission prompt and no
/// paste control, so a user gesture in the page stands in for both.</summary>
public sealed class WindowClipboard(SessionClipboard store, UserActivation activation) : Starling.Dom.Events.EventTarget
{
    public SessionClipboard Store { get; } = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Clipboard API "check clipboard read permission".</summary>
    public bool MayRead => activation.IsActive;

    /// <summary>Clipboard API "check clipboard write permission".</summary>
    public bool MayWrite => activation.IsActive;
}

/// <summary>Clipboard API <c>ClipboardEvent</c>.</summary>
public sealed class ClipboardEvent(string type, Starling.Dom.Events.EventInit init) : Starling.Dom.Events.Event(type, init)
{
    public DataTransfer? ClipboardData { get; init; }
}
