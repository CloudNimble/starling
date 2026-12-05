// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cssom;

namespace Starling.Css.TypedOm;

/// <summary>
/// CSS Typed OM 1 § 4.3 <c>CSSNumericValue</c>. A value's type is fixed when it
/// is built: a math value's operands cannot change and a unit value's unit is
/// read-only.
/// </summary>
public abstract class CssNumericValue : CssStyleValue
{
    // Script builds trees from shared operands, so the limits count nodes as a
    // walk visits them, not distinct objects. Every tree walk recurses once per level.
    internal const int MaxDepth = 64;
    internal const int MaxNodes = 10_000;

    private protected CssNumericValue(CssNumericType type, int depth, int nodes)
    {
        if (depth > MaxDepth || nodes > MaxNodes)
        {
            throw new CssTypeError("The math expression is too deeply nested or too large.");
        }

        NumericType = type;
        Depth = depth;
        Nodes = nodes;
    }

    public CssNumericType NumericType { get; }

    internal int Depth { get; }

    internal int Nodes { get; }

    /// <summary>CSS Typed OM 1 <c>CSSNumericValue.parse()</c>. Throws a SyntaxError
    /// DOMException when the text is not one number, dimension, percentage or math
    /// function with a valid type.</summary>
    public static CssNumericValue Parse(string cssText) => CssStyleValueParser.ParseNumeric(cssText);

    /// <summary>Throws <see cref="CssTypeError"/> when the types cannot be added.</summary>
    public CssNumericValue Add(IReadOnlyList<CssNumericValue> values)
    {
        List<CssNumericValue> all = this is CssMathSum sum ? [.. sum.Values.Items, .. values] : [this, .. values];
        if (SameUnit(all) is { } unit)
        {
            double total = 0;
            foreach (var item in all)
            {
                total += ((CssUnitValue)item).Value;
            }

            return new CssUnitValue(total, unit);
        }

        return new CssMathSum(all);
    }

    /// <summary>Throws <see cref="CssTypeError"/> when the types cannot be added.</summary>
    public CssNumericValue Sub(IReadOnlyList<CssNumericValue> values) => Add([.. values.Select(v => v.Negate())]);

    /// <summary>Throws <see cref="CssTypeError"/> when the types cannot be multiplied.</summary>
    public CssNumericValue Mul(IReadOnlyList<CssNumericValue> values)
    {
        List<CssNumericValue> all = this is CssMathProduct product ? [.. product.Values.Items, .. values] : [this, .. values];
        if (all.All(v => v is CssUnitValue))
        {
            var units = all.Cast<CssUnitValue>().Where(v => v.Unit != CssUnits.Number).ToList();
            if (units.Count <= 1)
            {
                double result = 1;
                foreach (var item in all)
                {
                    result *= ((CssUnitValue)item).Value;
                }

                return new CssUnitValue(result, units.Count == 0 ? CssUnits.Number : units[0].Unit);
            }
        }

        return new CssMathProduct(all);
    }

    /// <summary>Throws <see cref="CssRangeError"/> when a divisor is the number zero. Throws <see cref="CssTypeError"/> when the types cannot be multiplied.</summary>
    public CssNumericValue Div(IReadOnlyList<CssNumericValue> values) => Mul([.. values.Select(v => v.Invert())]);

    /// <summary>Throws <see cref="CssTypeError"/> when the types cannot be added.</summary>
    public CssNumericValue Min(IReadOnlyList<CssNumericValue> values) => MinMax(values, max: false);

    /// <summary>Throws <see cref="CssTypeError"/> when the types cannot be added.</summary>
    public CssNumericValue Max(IReadOnlyList<CssNumericValue> values) => MinMax(values, max: true);

    private CssNumericValue MinMax(IReadOnlyList<CssNumericValue> values, bool max)
    {
        List<CssNumericValue> all = (this, max) switch
        {
            (CssMathMax m, true) => [.. m.Values.Items, .. values],
            (CssMathMin m, false) => [.. m.Values.Items, .. values],
            _ => [this, .. values],
        };
        if (SameUnit(all) is { } unit)
        {
            double result = ((CssUnitValue)all[0]).Value;
            foreach (var item in all.Skip(1))
            {
                double value = ((CssUnitValue)item).Value;
                result = max ? Math.Max(result, value) : Math.Min(result, value);
            }

            return new CssUnitValue(result, unit);
        }

        return max ? new CssMathMax(all) : new CssMathMin(all);
    }

    /// <summary>Whether every value is an <see href="https://drafts.css-houdini.org/css-typed-om-1/#equal-numeric-value">equal numeric value</see> to this one.</summary>
    public bool EqualsAll(IReadOnlyList<CssNumericValue> values) => values.All(v => EqualNumeric(this, v));

    internal static bool EqualNumeric(CssNumericValue value1, CssNumericValue value2) => (value1, value2) switch
    {
        _ when value1.GetType() != value2.GetType() => false,
        (CssUnitValue a, CssUnitValue b) => a.Unit == b.Unit && a.Value.Equals(b.Value),
        (CssMathVariadic a, CssMathVariadic b) => a.Values.Items.Count == b.Values.Items.Count
            && a.Values.Items.Zip(b.Values.Items).All(pair => EqualNumeric(pair.First, pair.Second)),
        (CssMathNegate a, CssMathNegate b) => EqualNumeric(a.Value, b.Value),
        (CssMathInvert a, CssMathInvert b) => EqualNumeric(a.Value, b.Value),
        (CssMathClamp a, CssMathClamp b) => EqualNumeric(a.Lower, b.Lower) && EqualNumeric(a.Value, b.Value) && EqualNumeric(a.Upper, b.Upper),
        _ => false,
    };

    /// <summary>"Negate a CSSNumericValue".</summary>
    public CssNumericValue Negate() => this switch
    {
        CssMathNegate negate => negate.Value,
        CssUnitValue unit => new CssUnitValue(-unit.Value, unit.Unit),
        _ => new CssMathNegate(this),
    };

    /// <summary>"Invert a CSSNumericValue".</summary>
    /// <exception cref="CssRangeError">The value is the number zero.</exception>
    public CssNumericValue Invert() => this switch
    {
        CssMathInvert invert => invert.Value,
        CssUnitValue { Unit: CssUnits.Number, Value: 0 } => throw new CssRangeError("Cannot divide by zero."),
        CssUnitValue { Unit: CssUnits.Number } unit => new CssUnitValue(1 / unit.Value, CssUnits.Number),
        _ => new CssMathInvert(this),
    };

    /// <summary>The <c>to()</c> method.</summary>
    /// <exception cref="Starling.Dom.DomException">SyntaxError: the unit is unknown.</exception>
    /// <exception cref="CssTypeError">The value cannot be expressed in the unit.</exception>
    public CssUnitValue To(string unit)
    {
        if (!CssUnits.TryGet(unit, out var target))
        {
            throw TypedOmErrors.Syntax($"'{unit}' is not a CSS unit.");
        }

        var sum = CssSumValue.Create(this) ?? throw new CssTypeError("The value has no single unit.");
        if (sum.Count != 1 || sum[0].ToUnitValue() is not { } item || item.ConvertTo(target) is not { } result)
        {
            throw new CssTypeError($"The value cannot be converted to '{target.Name}'.");
        }

        return result;
    }

    /// <summary>The <c>toSum()</c> method.</summary>
    /// <exception cref="Starling.Dom.DomException">SyntaxError: a unit is unknown.</exception>
    /// <exception cref="CssTypeError">The value has a unit that is not asked for, or cannot be summed.</exception>
    public CssMathSum ToSum(IReadOnlyList<string> units)
    {
        var targets = new List<CssUnit>(units.Count);
        foreach (string unit in units)
        {
            targets.Add(CssUnits.TryGet(unit, out var known) ? known : throw TypedOmErrors.Syntax($"'{unit}' is not a CSS unit."));
        }

        var sum = CssSumValue.Create(this) ?? throw new CssTypeError("The value cannot be expressed as a sum.");
        var values = new List<CssUnitValue>(sum.Count);
        foreach (var item in sum)
        {
            values.Add(item.ToUnitValue() ?? throw new CssTypeError("A term of the value has a compound unit."));
        }

        if (targets.Count == 0)
        {
            return new CssMathSum([.. values.OrderBy(v => v.Unit, StringComparer.Ordinal)]);
        }

        var result = new List<CssNumericValue>(targets.Count);
        foreach (var target in targets)
        {
            double total = 0;
            var remaining = new List<CssUnitValue>(values.Count);
            foreach (var value in values)
            {
                if (value.ConvertTo(target) is { } converted)
                {
                    total += converted.Value;
                }
                else
                {
                    remaining.Add(value);
                }
            }

            values = remaining;
            result.Add(new CssUnitValue(total, target.Name));
        }

        return values.Count == 0 ? new CssMathSum(result) : throw new CssTypeError("The value has units that were not asked for.");
    }

    /// <summary>"Serialize a CSSNumericValue".</summary>
    internal override string Serialize() => SerializeNested(nested: false, parenless: false);

    internal abstract string SerializeNested(bool nested, bool parenless);

    private static string? SameUnit(List<CssNumericValue> values)
    {
        if (values.Count == 0 || values[0] is not CssUnitValue first)
        {
            return null;
        }

        return values.All(v => v is CssUnitValue u && u.Unit == first.Unit) ? first.Unit : null;
    }
}

/// <summary>CSS Typed OM 1 § 4.3.2 <c>CSSUnitValue</c>.</summary>
public sealed class CssUnitValue : CssNumericValue
{
    private CssUnitValue(double value, CssUnit unit) : base(CssNumericType.FromUnit(unit), 1, 1)
    {
        Value = value;
        Unit = unit.Name;
    }

    /// <summary>Throws <see cref="CssTypeError"/> when <paramref name="unit"/> is not a unit.</summary>
    public CssUnitValue(double value, string unit) : this(value, Known(unit))
    {
    }

    /// <summary>The units with a <c>CSS</c> namespace factory, each named like its factory.</summary>
    public static IReadOnlyList<string> FactoryUnits => CssUnits.FactoryNames;

    public double Value { get; set; }

    /// <summary>The unit in its canonical spelling, such as <c>px</c>, <c>percent</c> or <c>number</c>.</summary>
    public string Unit { get; }

    private static CssUnit Known(string unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        return CssUnits.TryGet(unit, out var known) ? known : throw new CssTypeError($"'{unit}' is not a CSS unit.");
    }

    /// <summary>"Convert a CSSUnitValue"; null for an incompatible unit.</summary>
    internal CssUnitValue? ConvertTo(CssUnit target)
    {
        var unit = Known(Unit);
        return CssUnits.AreCompatible(unit, target) ? new CssUnitValue(Value * unit.Ratio / target.Ratio, target) : null;
    }

    /// <summary>The value in the canonical unit of its compatible set.</summary>
    internal (double Value, string Unit) Canonical()
    {
        var unit = Known(Unit);
        return (Value * unit.Ratio, unit.Canonical);
    }

    internal override string SerializeNested(bool nested, bool parenless) => SerializeWithMinimum(null);

    /// <summary>"Serialize a CSSUnitValue". A value below <paramref name="minimum"/>
    /// is wrapped in <c>calc()</c>, which keeps it out of range checks at parse time.</summary>
    internal string SerializeWithMinimum(double? minimum)
    {
        string suffix = Unit switch
        {
            CssUnits.Number => string.Empty,
            CssUnits.Percent => "%",
            _ => Unit,
        };
        if (!double.IsFinite(Value))
        {
            // CSS Values 4 § 10.12: a non-finite value serializes as a calc() keyword.
            string keyword = double.IsNaN(Value) ? "NaN" : Value > 0 ? "infinity" : "-infinity";
            return suffix.Length == 0 ? $"calc({keyword})" : $"calc({keyword} * 1{suffix})";
        }

        string text = CssValueSerializer.SerializeNumber(Value) + suffix;
        return minimum is { } min && Value < min ? $"calc({text})" : text;
    }
}
