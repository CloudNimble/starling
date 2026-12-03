// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Common.Encoding;

public static class BinaryBase64
{
    public static string? Encode(string binary)
    {
        foreach (char ch in binary)
        {
            if (ch > byte.MaxValue)
            {
                return null;
            }
        }

        return Convert.ToBase64String(System.Text.Encoding.Latin1.GetBytes(binary));
    }

    public static string? Decode(string encoded)
    {
        var text = new StringBuilder(encoded.Length);
        foreach (var ch in encoded)
        {
            if (ch is not ('\t' or '\n' or '\f' or '\r' or ' '))
            {
                text.Append(ch);
            }
        }

        var remainder = text.Length % 4;
        if (remainder == 1)
        {
            return null;
        }

        if (remainder != 0)
        {
            text.Append('=', 4 - remainder);
        }

        try
        {
            return System.Text.Encoding.Latin1.GetString(Convert.FromBase64String(text.ToString()));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
