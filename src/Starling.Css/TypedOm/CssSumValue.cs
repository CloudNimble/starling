// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.TypedOm;

/// <summary>One term of a sum value: a number and a unit map. The map is sorted
/// by unit and holds no zero powers, so equal maps compare equal item by item.</summary>
internal sealed record CssSumTerm(double Value, IReadOnlyList<(string Unit, int Power)> Units)
{
    public bool SameUnits(CssSumTerm other) => Units.SequenceEqual(other.Units);

    /// <summary>"Create a CSSUnitValue from a sum value item"; null on failure.</summary>
    public CssUnitValue? ToUnitValue() => Units switch
    {
        [] => new CssUnitValue(Value, CssUnits.Number),
        [(var unit, 1)] => new CssUnitValue(Value, unit),
        _ => null,
    };

    public static IReadOnlyList<(string Unit, int Power)> Product(IReadOnlyList<(string Unit, int Power)> units1, IReadOnlyList<(string Unit, int Power)> units2)
    {
        var result = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (unit, power) in units1.Concat(units2))
        {
            result[unit] = result.GetValueOrDefault(unit) + power;
        }

        return [.. result.Where(e => e.Value != 0).Select(e => (e.Key, e.Value))];
    }
}

/// <summary>
/// CSS Typed OM 1 § 4.3.1 "create a sum value". The steps return null where the
/// spec returns failure. A product of sums multiplies their term counts, so a sum
/// with more than <see cref="MaxTerms"/> terms also fails.
/// </summary>
internal static class CssSumValue
{
    private const int MaxTerms = 1024;

    public static List<CssSumTerm>? Create(CssNumericValue value)
    {
        var result = CreateCore(value);
        return result is { Count: > MaxTerms } ? null : result;
    }

    private static List<CssSumTerm>? CreateCore(CssNumericValue value)
    {
        switch (value)
        {
            case CssUnitValue unit:
                {
                    var (number, canonical) = unit.Canonical();
                    return canonical == CssUnits.Number ? [new(number, [])] : [new(number, [(canonical, 1)])];
                }

            case CssMathSum sum:
                {
                    var values = new List<CssSumTerm>();
                    foreach (var item in sum.Values.Items)
                    {
                        if (Create(item) is not { } terms)
                        {
                            return null;
                        }

                        foreach (var term in terms)
                        {
                            int index = values.FindIndex(v => v.SameUnits(term));
                            if (index >= 0)
                            {
                                values[index] = values[index] with { Value = values[index].Value + term.Value };
                            }
                            else
                            {
                                values.Add(term);
                            }
                        }
                    }

                    var type = TypeOf(values[0]);
                    foreach (var term in values.Skip(1))
                    {
                        type = type is null || TypeOf(term) is not { } next ? null : CssNumericType.Add(type, next);
                    }

                    return type is null ? null : values;
                }

            case CssMathNegate negate:
                return Create(negate.Value)?.Select(t => t with { Value = -t.Value }).ToList();

            case CssMathProduct product:
                {
                    List<CssSumTerm> values = [new(1, [])];
                    foreach (var item in product.Values.Items)
                    {
                        if (Create(item) is not { } next || (long)values.Count * next.Count > MaxTerms)
                        {
                            return null;
                        }

                        var temp = new List<CssSumTerm>(values.Count * next.Count);
                        foreach (var item1 in values)
                        {
                            foreach (var item2 in next)
                            {
                                temp.Add(new(item1.Value * item2.Value, CssSumTerm.Product(item1.Units, item2.Units)));
                            }
                        }

                        values = temp;
                    }

                    return values;
                }

            case CssMathInvert invert:
                {
                    if (Create(invert.Value) is not [var term])
                    {
                        return null;
                    }

                    return [new(1 / term.Value, [.. term.Units.Select(u => (u.Unit, -u.Power))])];
                }

            case CssMathMin or CssMathMax:
                {
                    var items = ((CssMathVariadic)value).Values.Items;
                    var args = new List<CssSumTerm>(items.Count);
                    foreach (var item in items)
                    {
                        if (Create(item) is not [var term] || (args.Count > 0 && !args[0].SameUnits(term)))
                        {
                            return null;
                        }

                        args.Add(term);
                    }

                    bool max = value is CssMathMax;
                    var chosen = args[0];
                    foreach (var term in args.Skip(1))
                    {
                        if (max ? term.Value > chosen.Value : term.Value < chosen.Value)
                        {
                            chosen = term;
                        }
                    }

                    return [chosen];
                }

            case CssMathClamp clamp:
                {
                    if (Create(clamp.Lower) is not [var lower] || Create(clamp.Value) is not [var center] || Create(clamp.Upper) is not [var upper]
                        || !lower.SameUnits(center) || !center.SameUnits(upper))
                    {
                        return null;
                    }

                    return [center with { Value = Math.Max(lower.Value, Math.Min(center.Value, upper.Value)) }];
                }

            default:
                return null;
        }
    }

    // "Create a type from a unit map".
    private static CssNumericType? TypeOf(CssSumTerm term)
    {
        var type = CssNumericType.Number;
        foreach (var (unit, power) in term.Units)
        {
            if (CssNumericType.FromUnit(unit) is not { } single)
            {
                return null;
            }

            var baseType = single.Entries.Single().BaseType;
            type = CssNumericType.Multiply(type, single.WithPower(baseType, power));
            if (type is null)
            {
                return null;
            }
        }

        return type;
    }
}
