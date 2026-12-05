// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.TypedOm;

/// <summary>CSS Typed OM 1 § 4.4 base types, in the order a type lists them.</summary>
public enum CssNumericBaseType
{
    Length,
    Angle,
    Time,
    Frequency,
    Resolution,
    Flex,
    Percent,
}

/// <summary>
/// The <see href="https://drafts.css-houdini.org/css-typed-om-1/#numeric-typing">type</see>
/// of a numeric value: an exponent for each base type and a percent hint. A zero
/// exponent and an absent entry mean the same thing, so the type keeps one
/// exponent per base type.
/// </summary>
public sealed class CssNumericType : IEquatable<CssNumericType>
{
    private const int Count = 7;
    private readonly int[] _powers;

    private CssNumericType(int[] powers, CssNumericBaseType? percentHint)
    {
        _powers = powers;
        PercentHint = percentHint;
    }

    /// <summary>The type of a number: no entries and no hint.</summary>
    public static CssNumericType Number { get; } = new(new int[Count], null);

    /// <summary>Null, or the base type that a percentage resolves against.</summary>
    public CssNumericBaseType? PercentHint { get; }

    public int this[CssNumericBaseType baseType] => _powers[(int)baseType];

    /// <summary>The non-zero entries in base type order.</summary>
    public IEnumerable<(CssNumericBaseType BaseType, int Power)> Entries
    {
        get
        {
            for (int i = 0; i < Count; i++)
            {
                if (_powers[i] != 0)
                {
                    yield return ((CssNumericBaseType)i, _powers[i]);
                }
            }
        }
    }

    /// <summary>"Create a type" from a unit; null where the spec returns failure.</summary>
    public static CssNumericType? FromUnit(string unit) =>
        CssUnits.TryGet(unit, out var known) ? FromUnit(known) : null;

    internal static CssNumericType FromUnit(CssUnit unit)
    {
        var powers = new int[Count];
        if (unit.BaseType is { } baseType)
        {
            powers[(int)baseType] = 1;
        }

        return new CssNumericType(powers, null);
    }

    /// <summary>"Add two types"; null where the types cannot be added.</summary>
    public static CssNumericType? Add(CssNumericType type1, CssNumericType type2)
    {
        var powers1 = (int[])type1._powers.Clone();
        var powers2 = (int[])type2._powers.Clone();
        var hint1 = type1.PercentHint;
        var hint2 = type2.PercentHint;
        if (hint1 is { } a && hint2 is { } b && a != b)
        {
            return null;
        }

        if (hint1 is { } h1 && hint2 is null)
        {
            ApplyPercentHint(powers2, h1);
            hint2 = h1;
        }
        else if (hint2 is { } h2 && hint1 is null)
        {
            ApplyPercentHint(powers1, h2);
            hint1 = h2;
        }

        if (powers1.AsSpan().SequenceEqual(powers2))
        {
            return new CssNumericType(powers1, hint1);
        }

        bool hasPercent = powers1[(int)CssNumericBaseType.Percent] != 0 || powers2[(int)CssNumericBaseType.Percent] != 0;
        bool hasOther = HasNonPercent(powers1) || HasNonPercent(powers2);
        if (!hasPercent || !hasOther)
        {
            return null;
        }

        for (int i = 0; i < Count; i++)
        {
            var hint = (CssNumericBaseType)i;
            if (hint == CssNumericBaseType.Percent)
            {
                continue;
            }

            var trial1 = (int[])powers1.Clone();
            var trial2 = (int[])powers2.Clone();
            ApplyPercentHint(trial1, hint);
            ApplyPercentHint(trial2, hint);
            if (trial1.AsSpan().SequenceEqual(trial2))
            {
                return new CssNumericType(trial1, hint);
            }
        }

        return null;
    }

    /// <summary>"Multiply two types"; null when the percent hints differ.</summary>
    public static CssNumericType? Multiply(CssNumericType type1, CssNumericType type2)
    {
        var powers1 = (int[])type1._powers.Clone();
        var powers2 = (int[])type2._powers.Clone();
        var hint1 = type1.PercentHint;
        var hint2 = type2.PercentHint;
        if (hint1 is { } a && hint2 is { } b && a != b)
        {
            return null;
        }

        if (hint1 is { } h1 && hint2 is null)
        {
            ApplyPercentHint(powers2, h1);
        }
        else if (hint2 is { } h2 && hint1 is null)
        {
            ApplyPercentHint(powers1, h2);
            hint1 = h2;
        }

        for (int i = 0; i < Count; i++)
        {
            powers1[i] += powers2[i];
        }

        return new CssNumericType(powers1, hint1);
    }

    /// <summary>"Invert a type".</summary>
    public CssNumericType Invert()
    {
        var powers = new int[Count];
        for (int i = 0; i < Count; i++)
        {
            powers[i] = -_powers[i];
        }

        return new CssNumericType(powers, PercentHint);
    }

    /// <summary>The type with one base type raised to <paramref name="power"/>.</summary>
    internal CssNumericType WithPower(CssNumericBaseType baseType, int power)
    {
        var powers = (int[])_powers.Clone();
        powers[(int)baseType] = power;
        return new CssNumericType(powers, PercentHint);
    }

    /// <summary>Matches a single base type with exponent 1, such as &lt;length&gt;.
    /// With <paramref name="percentages"/>, the context resolves percentages against
    /// that base type, so a hint of that type also matches.</summary>
    public bool Matches(CssNumericBaseType baseType, bool percentages = false) =>
        IsOnly(baseType) && (PercentHint is null || (percentages && PercentHint == baseType));

    /// <summary>Matches &lt;percentage&gt;.</summary>
    public bool MatchesPercentage() =>
        IsOnly(CssNumericBaseType.Percent) && PercentHint is null or CssNumericBaseType.Percent;

    /// <summary>Matches &lt;length-percentage&gt; and the other mixed productions.</summary>
    public bool MatchesWithPercentage(CssNumericBaseType baseType) => Matches(baseType, percentages: true) || MatchesPercentage();

    /// <summary>Matches &lt;number&gt; in a context with no percentages.</summary>
    public bool MatchesNumber() => !_powers.Any(p => p != 0) && PercentHint is null;

    private bool IsOnly(CssNumericBaseType baseType)
    {
        for (int i = 0; i < Count; i++)
        {
            if (_powers[i] != (i == (int)baseType ? 1 : 0))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasNonPercent(int[] powers)
    {
        for (int i = 0; i < Count; i++)
        {
            if (i != (int)CssNumericBaseType.Percent && powers[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    // "Apply the percent hint": the percentage exponent moves onto the hint.
    private static void ApplyPercentHint(int[] powers, CssNumericBaseType hint)
    {
        if (hint == CssNumericBaseType.Percent)
        {
            return;
        }

        powers[(int)hint] += powers[(int)CssNumericBaseType.Percent];
        powers[(int)CssNumericBaseType.Percent] = 0;
    }

    public bool Equals(CssNumericType? other) =>
        other is not null && PercentHint == other.PercentHint && _powers.AsSpan().SequenceEqual(other._powers);

    public override bool Equals(object? obj) => Equals(obj as CssNumericType);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (int power in _powers)
        {
            hash.Add(power);
        }

        hash.Add(PercentHint);
        return hash.ToHashCode();
    }
}
