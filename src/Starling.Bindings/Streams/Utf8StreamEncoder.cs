// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Bindings.Streams;

/// <summary>
/// The UTF-8 encoder of a <c>TextEncoderStream</c>
/// (<see href="https://encoding.spec.whatwg.org/#interface-textencoderstream"/>).
/// A leading surrogate at the end of a chunk waits for the next chunk, so a
/// surrogate pair split across chunks encodes as one scalar value.
/// </summary>
internal sealed class Utf8StreamEncoder
{
    private static readonly byte[] ReplacementBytes = [0xEF, 0xBF, 0xBD];

    private char? _leadingSurrogate;

    /// <summary>Encodes one chunk. Returns an empty array when the chunk
    /// produces no bytes.</summary>
    public byte[] Encode(string chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        var output = new List<byte>(chunk.Length);
        Span<byte> scratch = stackalloc byte[4];
        int index = 0;
        while (index < chunk.Length)
        {
            char item = chunk[index];
            Rune scalar;
            if (_leadingSurrogate is { } leading)
            {
                _leadingSurrogate = null;
                if (char.IsLowSurrogate(item))
                {
                    scalar = new Rune(leading, item);
                    index++;
                }
                else
                {
                    // The item is read again on the next pass.
                    scalar = Rune.ReplacementChar;
                }
            }
            else if (char.IsHighSurrogate(item))
            {
                _leadingSurrogate = item;
                index++;
                continue;
            }
            else
            {
                scalar = char.IsLowSurrogate(item) ? Rune.ReplacementChar : new Rune(item);
                index++;
            }

            int length = scalar.EncodeToUtf8(scratch);
            for (int i = 0; i < length; i++)
            {
                output.Add(scratch[i]);
            }
        }

        return [.. output];
    }

    /// <summary>The bytes for a leading surrogate left at the end of the
    /// stream: U+FFFD, or nothing.</summary>
    public byte[] Flush()
    {
        if (_leadingSurrogate is null)
        {
            return [];
        }

        _leadingSurrogate = null;
        return [.. ReplacementBytes];
    }
}
