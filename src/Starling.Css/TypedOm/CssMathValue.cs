// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Css.TypedOm;

/// <summary>CSS Typed OM 1 <c>CSSMathOperator</c>. The generated binding maps
/// each member to the IDL enumeration value of the same name.</summary>
#pragma warning disable CA1707, IDE1006
public enum CSSMathOperator
#pragma warning restore CA1707, IDE1006
{
    Sum,
    Product,
    Negate,
    Invert,
    Min,
    Max,
    Clamp,
}

/// <summary>CSS Typed OM 1 § 4.3.3 <c>CSSMathValue</c>: a math expression node.</summary>
public abstract class CssMathValue : CssNumericValue
{
    private protected CssMathValue(CssNumericType type, IReadOnlyList<CssNumericValue> operands)
        : base(type, 1 + operands.Max(o => o.Depth), (int)Math.Min(int.MaxValue, 1 + operands.Sum(o => (long)o.Nodes)))
    {
    }

    public abstract CSSMathOperator Operator { get; }

    private protected static CssNumericType Added(IReadOnlyList<CssNumericValue> values)
    {
        var type = values[0].NumericType;
        foreach (var value in values.Skip(1))
        {
            type = CssNumericType.Add(type, value.NumericType) ?? throw new CssTypeError("The operands have types that cannot be added.");
        }

        return type;
    }

    private protected static IReadOnlyList<CssNumericValue> NonEmpty(IReadOnlyList<CssNumericValue> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count == 0 ? throw TypedOmErrors.Syntax("A math expression needs at least one operand.") : args;
    }
}

/// <summary>A math value with a list of operands.</summary>
public abstract class CssMathVariadic : CssMathValue
{
    private protected CssMathVariadic(CssNumericType type, IReadOnlyList<CssNumericValue> args) : base(type, args)
    {
        Values = new CssNumericArray(args);
    }

    public CssNumericArray Values { get; }
}

/// <summary><c>CSSMathSum</c>.</summary>
public sealed class CssMathSum : CssMathVariadic
{
    /// <summary>Throws a SyntaxError DOMException when there are no operands. Throws <see cref="CssTypeError"/> when the operand types cannot be added.</summary>
    public CssMathSum(IReadOnlyList<CssNumericValue> args) : base(Added(NonEmpty(args)), args)
    {
    }

    public override CSSMathOperator Operator => CSSMathOperator.Sum;

    internal override string SerializeNested(bool nested, bool parenless)
    {
        var text = new StringBuilder();
        Open(text, nested, parenless);
        var items = Values.Items;
        text.Append(items[0].SerializeNested(nested: true, parenless: false));
        foreach (var arg in items.Skip(1))
        {
            if (arg is CssMathNegate negate)
            {
                text.Append(" - ").Append(negate.Value.SerializeNested(nested: true, parenless: false));
            }
            else
            {
                text.Append(" + ").Append(arg.SerializeNested(nested: true, parenless: false));
            }
        }

        return Close(text, parenless);
    }

    internal static void Open(StringBuilder text, bool nested, bool parenless)
    {
        if (!parenless)
        {
            text.Append(nested ? "(" : "calc(");
        }
    }

    internal static string Close(StringBuilder text, bool parenless) => (parenless ? text : text.Append(')')).ToString();
}

/// <summary><c>CSSMathProduct</c>.</summary>
public sealed class CssMathProduct : CssMathVariadic
{
    /// <summary>Throws a SyntaxError DOMException when there are no operands. Throws <see cref="CssTypeError"/> when the operand types cannot be multiplied.</summary>
    public CssMathProduct(IReadOnlyList<CssNumericValue> args) : base(Multiplied(NonEmpty(args)), args)
    {
    }

    public override CSSMathOperator Operator => CSSMathOperator.Product;

    private static CssNumericType Multiplied(IReadOnlyList<CssNumericValue> values)
    {
        var type = values[0].NumericType;
        foreach (var value in values.Skip(1))
        {
            type = CssNumericType.Multiply(type, value.NumericType) ?? throw new CssTypeError("The operands have types that cannot be multiplied.");
        }

        return type;
    }

    internal override string SerializeNested(bool nested, bool parenless)
    {
        var text = new StringBuilder();
        CssMathSum.Open(text, nested, parenless);
        var items = Values.Items;
        text.Append(items[0].SerializeNested(nested: true, parenless: false));
        foreach (var arg in items.Skip(1))
        {
            if (arg is CssMathInvert invert)
            {
                text.Append(" / ").Append(invert.Value.SerializeNested(nested: true, parenless: false));
            }
            else
            {
                text.Append(" * ").Append(arg.SerializeNested(nested: true, parenless: false));
            }
        }

        return CssMathSum.Close(text, parenless);
    }
}

/// <summary><c>CSSMathMin</c>.</summary>
public sealed class CssMathMin : CssMathVariadic
{
    /// <summary>Throws a SyntaxError DOMException when there are no operands. Throws <see cref="CssTypeError"/> when the operand types cannot be added.</summary>
    public CssMathMin(IReadOnlyList<CssNumericValue> args) : base(Added(NonEmpty(args)), args)
    {
    }

    public override CSSMathOperator Operator => CSSMathOperator.Min;

    internal override string SerializeNested(bool nested, bool parenless) => Function("min", Values.Items);

    internal static string Function(string name, IEnumerable<CssNumericValue> args) =>
        name + "(" + string.Join(", ", args.Select(a => a.SerializeNested(nested: true, parenless: true))) + ")";
}

/// <summary><c>CSSMathMax</c>.</summary>
public sealed class CssMathMax : CssMathVariadic
{
    /// <summary>Throws a SyntaxError DOMException when there are no operands. Throws <see cref="CssTypeError"/> when the operand types cannot be added.</summary>
    public CssMathMax(IReadOnlyList<CssNumericValue> args) : base(Added(NonEmpty(args)), args)
    {
    }

    public override CSSMathOperator Operator => CSSMathOperator.Max;

    internal override string SerializeNested(bool nested, bool parenless) => CssMathMin.Function("max", Values.Items);
}

/// <summary><c>CSSMathClamp</c>.</summary>
public sealed class CssMathClamp : CssMathValue
{
    /// <summary>Throws <see cref="CssTypeError"/> when the operand types cannot be added.</summary>
    public CssMathClamp(CssNumericValue lower, CssNumericValue value, CssNumericValue upper)
        : base(Added([lower, value, upper]), [lower, value, upper])
    {
        Lower = lower;
        Value = value;
        Upper = upper;
    }

    public override CSSMathOperator Operator => CSSMathOperator.Clamp;

    public CssNumericValue Lower { get; }

    public CssNumericValue Value { get; }

    public CssNumericValue Upper { get; }

    internal override string SerializeNested(bool nested, bool parenless) => CssMathMin.Function("clamp", [Lower, Value, Upper]);
}

/// <summary><c>CSSMathNegate</c>.</summary>
public sealed class CssMathNegate : CssMathValue
{
    public CssMathNegate(CssNumericValue value) : base(value.NumericType, [value])
    {
        Value = value;
    }

    public override CSSMathOperator Operator => CSSMathOperator.Negate;

    public CssNumericValue Value { get; }

    internal override string SerializeNested(bool nested, bool parenless)
    {
        var text = new StringBuilder();
        CssMathSum.Open(text, nested, parenless);
        text.Append('-').Append(Value.SerializeNested(nested: true, parenless: false));
        return CssMathSum.Close(text, parenless);
    }
}

/// <summary><c>CSSMathInvert</c>.</summary>
public sealed class CssMathInvert : CssMathValue
{
    public CssMathInvert(CssNumericValue value) : base(value.NumericType.Invert(), [value])
    {
        Value = value;
    }

    public override CSSMathOperator Operator => CSSMathOperator.Invert;

    public CssNumericValue Value { get; }

    internal override string SerializeNested(bool nested, bool parenless)
    {
        var text = new StringBuilder();
        CssMathSum.Open(text, nested, parenless);
        text.Append("1 / ").Append(Value.SerializeNested(nested: true, parenless: false));
        return CssMathSum.Close(text, parenless);
    }
}

/// <summary>CSS Typed OM 1 <c>CSSNumericArray</c>: the read-only operands of a math value.</summary>
public sealed class CssNumericArray
{
    internal CssNumericArray(IReadOnlyList<CssNumericValue> items)
    {
        Items = [.. items];
    }

    public IReadOnlyList<CssNumericValue> Items { get; }

    public int Length => Items.Count;

    public CssNumericValue Item(int index) => Items[index];
}
