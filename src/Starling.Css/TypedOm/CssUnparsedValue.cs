// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Css.TypedOm;

/// <summary>One item of a <c>CSSUnparsedValue</c>: a string of component values
/// or a <c>var()</c> reference.</summary>
public abstract record CssUnparsedSegment
{
    private CssUnparsedSegment()
    {
    }

    public sealed record Text(string Value) : CssUnparsedSegment;

    public sealed record Variable(CssVariableReferenceValue Reference) : CssUnparsedSegment;
}

/// <summary>
/// CSS Typed OM 1 § 4.1 <c>CSSUnparsedValue</c>: a value with <c>var()</c>
/// references, kept as strings and references.
/// </summary>
public sealed class CssUnparsedValue : CssStyleValue
{
    // A fallback can hold the value that contains it, and shared fallbacks
    // repeat their text, so serialization bounds nesting, work and output size.
    private const int MaxNesting = 64;
    private const int MaxSegments = 100_000;
    private const int MaxLength = 1 << 24;

    private readonly List<CssUnparsedSegment> _tokens;

    public CssUnparsedValue(IEnumerable<CssUnparsedSegment> members)
    {
        _tokens = [.. members];
    }

    public int Length => _tokens.Count;

    public IReadOnlyList<CssUnparsedSegment> Segments => _tokens;

    public CssUnparsedSegment Item(int index) => _tokens[index];

    /// <summary>Sets an existing index, or appends at the index equal to the length.</summary>
    /// <exception cref="CssRangeError">The index is past the end.</exception>
    public void SetItem(CssUnparsedSegment value, int index)
    {
        ArgumentNullException.ThrowIfNull(value);
        if ((uint)index < (uint)_tokens.Count)
        {
            _tokens[index] = value;
        }
        else if (index == _tokens.Count)
        {
            _tokens.Add(value);
        }
        else
        {
            throw new CssRangeError($"Index {index} is past the end of a CSSUnparsedValue of length {_tokens.Count}.");
        }
    }

    internal override string Serialize()
    {
        var text = new StringBuilder();
        int budget = MaxSegments;
        Append(text, this, 0, ref budget);
        return text.ToString();
    }

    private static void Append(StringBuilder text, CssUnparsedValue value, int depth, ref int budget)
    {
        if (depth > MaxNesting)
        {
            throw new CssRangeError("The CSSUnparsedValue nests too deeply to serialize.");
        }

        foreach (var segment in value._tokens)
        {
            if (--budget < 0)
            {
                throw new CssRangeError("The CSSUnparsedValue is too large to serialize.");
            }

            switch (segment)
            {
                case CssUnparsedSegment.Text { Value: var s }:
                    Bounded(text, s);
                    break;
                case CssUnparsedSegment.Variable { Reference: var reference }:
                    Bounded(text, "var(");
                    Bounded(text, reference.Variable);
                    // The fallback's tokens keep their own leading whitespace, so the source spacing round-trips.
                    if (reference.Fallback is { } fallback)
                    {
                        text.Append(',');
                        Append(text, fallback, depth + 1, ref budget);
                    }

                    text.Append(')');
                    break;
            }
        }
    }

    private static void Bounded(StringBuilder text, string value)
    {
        if (text.Length + (long)value.Length > MaxLength)
        {
            throw new CssRangeError("The CSSUnparsedValue is too long to serialize.");
        }

        text.Append(value);
    }
}

/// <summary>CSS Typed OM 1 § 4.1 <c>CSSVariableReferenceValue</c>.</summary>
public sealed class CssVariableReferenceValue
{
    private string _variable;

    /// <summary>Throws <see cref="CssTypeError"/> when <paramref name="variable"/> is not a custom property name.</summary>
    public CssVariableReferenceValue(string variable, CssUnparsedValue? fallback)
    {
        _variable = Checked(variable);
        Fallback = fallback;
    }

    /// <summary>Throws <see cref="CssTypeError"/> when set to a name that is not a custom property name.</summary>
    public string Variable
    {
        get => _variable;
        set => _variable = Checked(value);
    }

    public CssUnparsedValue? Fallback { get; }

    private static string Checked(string variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return CssValueSource.IsCustom(variable)
            ? variable
            : throw new CssTypeError($"'{variable}' is not a custom property name.");
    }
}
