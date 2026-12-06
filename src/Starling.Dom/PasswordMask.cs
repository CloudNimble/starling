// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>The mask a password control shows: one character per code point of its value, so that a
/// surrogate pair is one mask character and every other UTF-16 unit is one.</summary>
public static class PasswordMask
{
    /// <summary>The number of mask characters for <paramref name="value"/>.</summary>
    public static int Length(ReadOnlySpan<char> value)
    {
        var length = value.Length;
        for (var i = 1; i < value.Length; i++)
        {
            if (char.IsLowSurrogate(value[i]) && char.IsHighSurrogate(value[i - 1]))
            {
                length--;
            }
        }

        return length;
    }

    /// <summary>The value offset where mask character <paramref name="shown"/> starts, or the value's length
    /// past the last.</summary>
    public static int ValueOffset(string value, int shown)
    {
        ArgumentNullException.ThrowIfNull(value);
        var offset = 0;
        for (var count = 0; count < shown && offset < value.Length; count++)
        {
            offset += offset + 1 < value.Length && char.IsHighSurrogate(value[offset]) && char.IsLowSurrogate(value[offset + 1]) ? 2 : 1;
        }

        return offset;
    }
}
