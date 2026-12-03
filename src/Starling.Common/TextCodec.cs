// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Common;

public sealed class TextEncoder
{
    public string Encoding => "utf-8";

    public byte[] Encode(string source) => System.Text.Encoding.UTF8.GetBytes(source);

    public (int Read, int Written) EncodeInto(string source, Span<byte> destination)
    {
        int read = 0;
        int written = 0;
        foreach (var rune in source.EnumerateRunes())
        {
            if (!rune.TryEncodeToUtf8(destination[written..], out int length))
            {
                break;
            }

            written += length;
            read += rune.Utf16SequenceLength;
        }

        return (read, written);
    }
}

public sealed class TextDecoder
{
    private readonly System.Text.Encoding _codec;

    public TextDecoder(string label, bool fatal, bool ignoreBom)
    {
        Encoding = label.Trim().ToLowerInvariant() switch
        {
            "" or "unicode-1-1-utf-8" or "unicode11utf8" or "unicode20utf8" or "utf-8" or "utf8" or "x-unicode20utf8" => "utf-8",
            "utf-16" or "utf-16le" => "utf-16le",
            "utf-16be" => "utf-16be",
            _ => throw new ArgumentOutOfRangeException(nameof(label), "Unsupported TextDecoder encoding"),
        };
        _codec = Encoding switch
        {
            "utf-16le" => new UnicodeEncoding(false, false, fatal),
            "utf-16be" => new UnicodeEncoding(true, false, fatal),
            _ => new UTF8Encoding(false, fatal),
        };
        Fatal = fatal;
        IgnoreBOM = ignoreBom;
    }

    public string Encoding
    {
        get;
    }
    public bool Fatal
    {
        get;
    }
    public bool IgnoreBOM
    {
        get;
    }

    public string Decode(ReadOnlySpan<byte> bytes)
    {
        var text = _codec.GetString(bytes);
        return !IgnoreBOM && text.StartsWith('\uFEFF') ? text[1..] : text;
    }
}
