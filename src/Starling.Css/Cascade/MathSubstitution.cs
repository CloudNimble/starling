// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Tokenizer;
using Starling.Css.Values;
using Starling.Dom;

namespace Starling.Css.Cascade;

/// <summary>
/// Computed-value-time substitution of <c>var()</c>, <c>env()</c> and
/// <c>attr()</c> inside a math function. CSS Variables L1 §3 replaces each
/// function with its component values; only then is the math function parsed
/// (CSS Values 4 §10), so operator precedence applies to the substituted tokens.
/// </summary>
internal static class MathSubstitution
{
    /// <summary>
    /// Returns the parsed math function, or null when the declaration is invalid
    /// at computed-value time (CSS Variables L1 §3.2): a reference has neither a
    /// value nor a fallback, or the substituted function does not parse.
    /// </summary>
    internal static CssValue? Resolve(
        CssUnsubstitutedMath math,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> customProperties,
        Element element)
    {
        var substituted = new List<CssComponentValue>(math.Function.Values.Count);
        if (!TrySubstitute(math.Function.Values, customProperties, element, substituted))
        {
            return null;
        }

        try
        {
            return CalcEvaluator.ParseFunction(math.Function.Name, substituted);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns the parsed color, or null when the declaration is invalid at
    /// computed-value time: a reference has neither a value nor a fallback, or
    /// the substituted function is not a valid color.
    /// </summary>
    internal static CssColor? ResolveColor(
        CssUnsubstitutedColor color,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> customProperties,
        Element element)
    {
        var substituted = new List<CssComponentValue>(color.Function.Values.Count);
        if (!TrySubstitute(color.Function.Values, customProperties, element, substituted))
        {
            return null;
        }

        try
        {
            return ColorParser.TryParseFunction(color.Function.Name, substituted, out var parsed) ? parsed : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns the longhand value of a substituted <c>font</c> or
    /// <c>font-family</c> declaration, or null when the declaration is invalid at
    /// computed-value time: a reference has neither a value nor a fallback, or
    /// the substituted declaration does not parse. A valid <c>font</c> that does
    /// not set the longhand resets it to its initial value.
    /// </summary>
    internal static CssValue? ResolveFont(
        CssUnsubstitutedFont font,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> customProperties,
        Element element)
    {
        var substituted = new List<CssComponentValue>(font.Values.Count);
        if (!TrySubstitute(font.Values, customProperties, element, substituted))
        {
            return null;
        }

        CssValue? result = null;
        foreach (var declaration in PropertyRegistry.Parse(new CssDeclaration(font.Property, substituted)))
        {
            if (declaration.Id == font.Longhand)
            {
                return declaration.Value;
            }

            result = PropertyRegistry.InitialValue(font.Longhand);
        }

        return result;
    }

    private static bool TrySubstitute(
        IReadOnlyList<CssComponentValue> values,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> customProperties,
        Element element,
        List<CssComponentValue> output)
    {
        for (var i = 0; i < values.Count; i++)
        {
            switch (values[i])
            {
                case CssFunction function when CssValueParser.IsSubstitutionFunction(function.Name):
                    if (!TrySubstituteReference(function, customProperties, element, output))
                    {
                        return false;
                    }

                    break;

                case CssFunction function:
                    {
                        var arguments = new List<CssComponentValue>(function.Values.Count);
                        if (!TrySubstitute(function.Values, customProperties, element, arguments))
                        {
                            return false;
                        }

                        output.Add(new CssFunction(function.Name, arguments));
                        break;
                    }

                case CssSimpleBlock block:
                    {
                        var contents = new List<CssComponentValue>(block.Values.Count);
                        if (!TrySubstitute(block.Values, customProperties, element, contents))
                        {
                            return false;
                        }

                        output.Add(new CssSimpleBlock(block.StartToken, contents));
                        break;
                    }

                default:
                    output.Add(values[i]);
                    break;
            }
        }

        return true;
    }

    private static bool TrySubstituteReference(
        CssFunction reference,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> customProperties,
        Element element,
        List<CssComponentValue> output)
    {
        var start = output.Count;
        if (TrySubstituteValue(reference, customProperties, element, output))
        {
            return true;
        }

        // The value may have been partly written before a nested reference failed.
        output.RemoveRange(start, output.Count - start);

        var comma = IndexOfComma(reference.Values);
        if (comma < 0)
        {
            return false;
        }

        var fallback = new List<CssComponentValue>(reference.Values.Count - comma - 1);
        for (var i = comma + 1; i < reference.Values.Count; i++)
        {
            fallback.Add(reference.Values[i]);
        }

        return TrySubstitute(fallback, customProperties, element, output);
    }

    private static bool TrySubstituteValue(
        CssFunction reference,
        IReadOnlyDictionary<string, IReadOnlyList<CssComponentValue>> customProperties,
        Element element,
        List<CssComponentValue> output)
    {
        if (reference.Name.Equals("var", StringComparison.OrdinalIgnoreCase))
        {
            return FirstIdent(reference.Values) is { } name
                && customProperties.TryGetValue(name, out var value)
                && TrySubstitute(value, customProperties, element, output);
        }

        if (reference.Name.Equals("attr", StringComparison.OrdinalIgnoreCase))
        {
            if (CssValueParser.Parse([reference]) is not CssAttrReference attr
                || element.GetAttribute(attr.AttrName) is not { } raw
                || ToNumericToken(AttrResolver.Coerce(raw, attr.TypeOrUnit)) is not { } token)
            {
                return false;
            }

            output.Add(new CssTokenValue(token));
            return true;
        }

        return CssValueParser.Parse([reference]) is CssEnvReference env
            && EnvironmentVariables.TryGetValue(env, out var envValue)
            && TrySubstitute(envValue, customProperties, element, output);
    }

    private static string? FirstIdent(IReadOnlyList<CssComponentValue> values)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is not CssTokenValue { Token: var token })
            {
                return null;
            }

            if (token.Type == CssTokenType.Whitespace)
            {
                continue;
            }

            return token.Type == CssTokenType.Ident ? token.Value : null;
        }

        return null;
    }

    private static int IndexOfComma(IReadOnlyList<CssComponentValue> values)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is CssTokenValue { Token.Type: CssTokenType.Comma })
            {
                return i;
            }
        }

        return -1;
    }

    // A math function takes numeric operands only; any other attr() type leaves
    // the reference without a usable value.
    private static CssToken? ToNumericToken(CssValue? value)
        => value switch
        {
            CssNumber number => new CssToken(CssTokenType.Number, Number: number.Value),
            CssPercentage percentage => new CssToken(CssTokenType.Percentage, Number: percentage.Value),
            CssLength length => new CssToken(CssTokenType.Dimension, Number: length.Value, Unit: length.Unit.ToCssText()),
            _ => null,
        };
}
