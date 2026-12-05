// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;

namespace Starling.Css.Geometry;

/// <summary>ECMAScript Number::toString for finite numbers, which the matrix
/// stringifier requires. Starling.Css cannot reach the script engine.</summary>
internal static class EcmaNumber
{
    public static string ToString(double value)
    {
        if (value == 0)
        {
            return "0";
        }

        // "R" gives the shortest digits that round-trip, as ECMAScript requires.
        string raw = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        int exponentAt = raw.IndexOfAny(['E', 'e']);
        string mantissa = exponentAt < 0 ? raw : raw[..exponentAt];
        int exponent = exponentAt < 0 ? 0 : int.Parse(raw[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        int dot = mantissa.IndexOf('.');
        string allDigits = dot < 0 ? mantissa : mantissa.Remove(dot, 1);

        // The value is 0.digits × 10^n.
        int n = (dot < 0 ? mantissa.Length : dot) + exponent;
        int leadingZeros = 0;
        while (allDigits[leadingZeros] == '0')
        {
            leadingZeros++;
        }

        string digits = allDigits[leadingZeros..].TrimEnd('0');
        n -= leadingZeros;
        int k = digits.Length;

        var text = new StringBuilder(value < 0 ? "-" : "");
        if (k <= n && n <= 21)
        {
            text.Append(digits).Append('0', n - k);
        }
        else if (0 < n && n <= 21)
        {
            text.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
        }
        else if (-6 < n && n <= 0)
        {
            text.Append("0.").Append('0', -n).Append(digits);
        }
        else
        {
            int e = n - 1;
            text.Append(digits[0]);
            if (k > 1)
            {
                text.Append('.').Append(digits, 1, k - 1);
            }

            text.Append('e').Append(e < 0 ? '-' : '+').Append(Math.Abs(e).ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }
}
