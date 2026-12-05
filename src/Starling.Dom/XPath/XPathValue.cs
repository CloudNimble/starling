// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;

namespace Starling.Dom.XPath;

/// <summary>One of the four XPath 1.0 object types (§1).</summary>
internal abstract class XPathValue
{
    public abstract bool ToBoolean();

    public abstract double ToNumber();

    public abstract string ToStringValue();
}

/// <summary>A node-set, kept in document order without duplicates.</summary>
internal sealed class XPathNodeSet(IReadOnlyList<Node> nodes) : XPathValue
{
    public static readonly XPathNodeSet Empty = new([]);

    public IReadOnlyList<Node> Nodes { get; } = nodes;

    public override bool ToBoolean() => Nodes.Count > 0;

    public override double ToNumber() => XPathNumber.Parse(ToStringValue());

    // §4.2: the string-value of the node first in document order, or "" for an empty set.
    public override string ToStringValue() => Nodes.Count == 0 ? "" : XPathTree.StringValue(Nodes[0]);
}

internal sealed class XPathString(string value) : XPathValue
{
    public string Value { get; } = value;

    public override bool ToBoolean() => Value.Length > 0;

    public override double ToNumber() => XPathNumber.Parse(Value);

    public override string ToStringValue() => Value;
}

internal sealed class XPathBoolean : XPathValue
{
    public static readonly XPathBoolean True = new(true);
    public static readonly XPathBoolean False = new(false);

    private XPathBoolean(bool value) => Value = value;

    public bool Value { get; }

    public static XPathBoolean Of(bool value) => value ? True : False;

    public override bool ToBoolean() => Value;

    public override double ToNumber() => Value ? 1 : 0;

    public override string ToStringValue() => Value ? "true" : "false";
}

internal sealed class XPathNumber(double value) : XPathValue
{
    public double Value { get; } = value;

    public override bool ToBoolean() => Value != 0 && !double.IsNaN(Value);

    public override double ToNumber() => Value;

    public override string ToStringValue() => Format(Value);

    /// <summary>§4.4 number(): optional whitespace, an optional minus sign, a Number, then
    /// optional whitespace. Anything else, including an exponent or a plus sign, is NaN.</summary>
    public static double Parse(string text)
    {
        var span = text.AsSpan();
        int start = 0;
        int end = span.Length;
        while (start < end && XPathLexer.IsWhitespace(span[start]))
        {
            start++;
        }

        while (end > start && XPathLexer.IsWhitespace(span[end - 1]))
        {
            end--;
        }

        var body = span[start..end];
        int i = body.Length > 0 && body[0] == '-' ? 1 : 0;
        int digits = 0;
        while (i < body.Length && char.IsAsciiDigit(body[i]))
        {
            i++;
            digits++;
        }

        if (i < body.Length && body[i] == '.')
        {
            i++;
            while (i < body.Length && char.IsAsciiDigit(body[i]))
            {
                i++;
                digits++;
            }
        }

        if (digits == 0 || i != body.Length)
        {
            return double.NaN;
        }

        return double.Parse(body, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    /// <summary>§4.2 string() of a number. NaN, Infinity and -Infinity are written by name. Integers
    /// have no decimal point. Other values use decimal notation without an exponent. Negative zero
    /// is "0".</summary>
    public static string Format(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "Infinity";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "-Infinity";
        }

        if (value == 0)
        {
            return "0";
        }

        // "R" gives the shortest digits that round-trip, possibly with an exponent.
        var roundTrip = value.ToString("R", CultureInfo.InvariantCulture);
        int e = roundTrip.IndexOfAny(['E', 'e']);
        if (e < 0)
        {
            return roundTrip;
        }

        bool negative = roundTrip[0] == '-';
        var mantissa = roundTrip.AsSpan(negative ? 1 : 0, e - (negative ? 1 : 0));
        int exponent = int.Parse(roundTrip.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var digits = new StringBuilder();
        int pointIndex = mantissa.Length;
        for (int k = 0; k < mantissa.Length; k++)
        {
            if (mantissa[k] == '.')
            {
                pointIndex = k;
            }
            else
            {
                digits.Append(mantissa[k]);
            }
        }

        int point = pointIndex + exponent;
        var result = new StringBuilder();
        if (negative)
        {
            result.Append('-');
        }

        if (point <= 0)
        {
            result.Append("0.").Append('0', -point).Append(digits);
        }
        else if (point >= digits.Length)
        {
            result.Append(digits).Append('0', point - digits.Length);
        }
        else
        {
            result.Append(digits, 0, point).Append('.').Append(digits, point, digits.Length - point);
        }

        return result.ToString();
    }
}
