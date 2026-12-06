// SPDX-License-Identifier: Apache-2.0
using System.Text.RegularExpressions;

namespace Starling.Common.Encoding;

/// <summary>An HTML byte stream decoded to text.</summary>
/// <param name="Text">The decoded characters, without a byte order mark.</param>
/// <param name="EncodingName">The Encoding Standard name of the document's encoding.</param>
public sealed record DecodedHtml(string Text, string EncodingName);

/// <summary>
/// HTML "determining the character encoding" for a fetched document:
/// byte order mark, then the transport <c>Content-Type</c> charset, then a
/// <c>&lt;meta&gt;</c> prescan of the first bytes, else UTF-8.
/// See <see href="https://html.spec.whatwg.org/multipage/parsing.html#determining-the-character-encoding"/>.
/// </summary>
public static partial class HtmlEncodingSniffer
{
    private const int PrescanLength = 1024 * 4;

    static HtmlEncodingSniffer()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }

    /// <summary>Decodes <paramref name="body"/> with the encoding the sniffing
    /// algorithm selects. <paramref name="contentType"/> may be null when the
    /// transport carries no type, as for a local file.</summary>
    public static DecodedHtml Decode(string? contentType, ReadOnlySpan<byte> body)
    {
        if (SniffBom(body) is { } bom)
        {
            return new DecodedHtml(DecoderFor(bom.Name).GetString(body[bom.Length..]), bom.Name);
        }

        var name = DetermineEncodingName(contentType, body);

        // Encoding §4.8: the replacement decoder emits one U+FFFD for any non-empty input.
        if (name == WhatwgEncodingLabels.Canonical.Replacement)
        {
            return new DecodedHtml(body.IsEmpty ? "" : "�", name);
        }

        return new DecodedHtml(DecoderFor(name).GetString(body), name);
    }

    /// <summary>Decodes a text or XML document: byte order mark, then the
    /// transport charset, else UTF-8. Unlike <see cref="Decode"/>, the body's
    /// markup does not choose the encoding.</summary>
    public static DecodedHtml DecodeText(string? contentType, ReadOnlySpan<byte> body)
    {
        if (SniffBom(body) is { } bom)
        {
            return new DecodedHtml(DecoderFor(bom.Name).GetString(body[bom.Length..]), bom.Name);
        }

        var name = ExtractCharset(contentType) is { } charset && WhatwgEncodingLabels.TryGetCanonicalName(charset) is { } transport
            ? transport
            : WhatwgEncodingLabels.Canonical.Utf8;
        if (name == WhatwgEncodingLabels.Canonical.Replacement)
        {
            return new DecodedHtml(body.IsEmpty ? "" : "\uFFFD", name);
        }

        return new DecodedHtml(DecoderFor(name).GetString(body), name);
    }

    /// <summary>Returns the Encoding Standard name the sniffing algorithm selects.</summary>
    public static string DetermineEncodingName(string? contentType, ReadOnlySpan<byte> body)
    {
        if (SniffBom(body) is { } bom)
        {
            return bom.Name;
        }

        if (ExtractCharset(contentType) is { } charset && WhatwgEncodingLabels.TryGetCanonicalName(charset) is { } transport)
        {
            return transport;
        }

        if (PrescanMeta(body) is { } declared)
        {
            return declared;
        }

        return WhatwgEncodingLabels.Canonical.Utf8;
    }

    /// <summary>Returns a decoder for an Encoding Standard name. Names that .NET
    /// cannot decode, and the replacement encoding, fall back to UTF-8.</summary>
    public static System.Text.Encoding DecoderFor(string encodingName) => encodingName switch
    {
        WhatwgEncodingLabels.Canonical.Utf8 => System.Text.Encoding.UTF8,
        WhatwgEncodingLabels.Canonical.Utf16Le => System.Text.Encoding.Unicode,
        WhatwgEncodingLabels.Canonical.Utf16Be => System.Text.Encoding.BigEndianUnicode,
        WhatwgEncodingLabels.Canonical.Replacement => System.Text.Encoding.UTF8,
        _ => TryGetEncoding(encodingName) ?? System.Text.Encoding.UTF8,
    };

    internal static (string Name, int Length)? SniffBom(ReadOnlySpan<byte> body) => body switch
    {
        [0xEF, 0xBB, 0xBF, ..] => (WhatwgEncodingLabels.Canonical.Utf8, 3),
        [0xFE, 0xFF, ..] => (WhatwgEncodingLabels.Canonical.Utf16Be, 2),
        [0xFF, 0xFE, ..] => (WhatwgEncodingLabels.Canonical.Utf16Le, 2),
        _ => null,
    };

    private static System.Text.Encoding? TryGetEncoding(string name)
    {
        try
        {
            return System.Text.Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? ExtractCharset(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType))
        {
            return null;
        }

        foreach (var raw in contentType.Split(';'))
        {
            var part = raw.Trim();
            const string prefix = "charset=";
            if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return part[prefix.Length..].Trim().Trim('"', '\'');
            }
        }

        return null;
    }

    private static string? PrescanMeta(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
        {
            return null;
        }

        var prefix = System.Text.Encoding.Latin1.GetString(body[..Math.Min(body.Length, PrescanLength)]);
        var name = MetaLabel(MetaCharsetRegex().Match(prefix)) ?? MetaLabel(MetaPragmaRegex().Match(prefix));

        // HTML prescan: a UTF-16 declaration cannot be true of bytes that were
        // readable as ASCII, so it means UTF-8.
        return name is WhatwgEncodingLabels.Canonical.Utf16Le or WhatwgEncodingLabels.Canonical.Utf16Be
            ? WhatwgEncodingLabels.Canonical.Utf8
            : name;
    }

    private static string? MetaLabel(Match match)
    {
        if (!match.Success)
        {
            return null;
        }

        var label = match.Groups["label"].Value;

        // HTML prescan maps x-user-defined, which has no .NET decoder, to windows-1252.
        if (WhatwgEncodingLabels.Normalize(label) == "x-user-defined")
        {
            return WhatwgEncodingLabels.Canonical.Windows1252;
        }

        return WhatwgEncodingLabels.TryGetCanonicalName(label);
    }

    [GeneratedRegex("""<meta\s[^>]*?charset\s*=\s*(?:"(?<label>[^"]*)"|'(?<label>[^']*)'|(?<label>[^\s"'>;/]+))""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MetaCharsetRegex();

    [GeneratedRegex("""<meta\s[^>]*http-equiv\s*=\s*["']?\s*content-type[^>]*content\s*=\s*["'][^"']*charset\s*=\s*["']?(?<label>[^\s"';]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MetaPragmaRegex();
}
