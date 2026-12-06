// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using System.Globalization;
using Starling.Css.Cascade;
using Starling.Css.Parser;
using Starling.Css.Tokenizer;
using Starling.Css.Values;

namespace Starling.Css.PropertiesValues;

/// <summary>
/// A parsed <c>syntax</c> descriptor of a registered custom property (CSS
/// Properties and Values API 1 §5): the universal syntax <c>*</c>, or
/// alternatives that each name a data type or an ident, with an optional
/// <c>+</c> (space-separated) or <c>#</c> (comma-separated) multiplier.
/// </summary>
internal sealed class CustomPropertySyntax
{
    private static readonly FrozenDictionary<string, DataType> DataTypes = new Dictionary<string, DataType>(StringComparer.Ordinal)
    {
        ["length"] = DataType.Length,
        ["number"] = DataType.Number,
        ["percentage"] = DataType.Percentage,
        ["length-percentage"] = DataType.LengthPercentage,
        ["color"] = DataType.Color,
        ["image"] = DataType.Image,
        ["url"] = DataType.Url,
        ["integer"] = DataType.Integer,
        ["angle"] = DataType.Angle,
        ["time"] = DataType.Time,
        ["resolution"] = DataType.Resolution,
        ["transform-function"] = DataType.TransformFunction,
        ["custom-ident"] = DataType.CustomIdent,
        ["transform-list"] = DataType.TransformList,
        ["string"] = DataType.String,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> TransformFunctions = FrozenSet.ToFrozenSet(
    [
        "matrix", "matrix3d", "translate", "translatex", "translatey", "translatez", "translate3d",
        "scale", "scalex", "scaley", "scalez", "scale3d", "rotate", "rotatex", "rotatey", "rotatez",
        "rotate3d", "skew", "skewx", "skewy", "perspective",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> ImageFunctions = FrozenSet.ToFrozenSet(
    [
        "linear-gradient", "radial-gradient", "conic-gradient", "repeating-linear-gradient",
        "repeating-radial-gradient", "repeating-conic-gradient", "image", "image-set",
        "-webkit-image-set", "cross-fade", "element", "paint",
    ], StringComparer.Ordinal);

    private readonly Component[] _alternatives;

    private CustomPropertySyntax(Component[] alternatives) => _alternatives = alternatives;

    /// <summary>The syntax <c>*</c>, which any token sequence matches.</summary>
    public static CustomPropertySyntax Universal { get; } = new([]);

    public bool IsUniversal => _alternatives.Length == 0;

    /// <summary>Parses a descriptor string. Returns false when it is not a valid
    /// syntax string (§5.4), which makes the registration invalid.</summary>
    public static bool TryParse(string text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CustomPropertySyntax? syntax)
    {
        syntax = null;
        var trimmed = text.AsSpan().Trim();
        if (trimmed is "*")
        {
            syntax = Universal;
            return true;
        }

        var alternatives = new List<Component>();
        foreach (var range in trimmed.Split('|'))
        {
            if (!TryParseComponent(trimmed[range].Trim(), out var component))
            {
                return false;
            }

            alternatives.Add(component);
        }

        syntax = new CustomPropertySyntax([.. alternatives]);
        return true;
    }

    private static bool TryParseComponent(ReadOnlySpan<char> text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Component? component)
    {
        component = null;
        var multiplier = Multiplier.None;
        if (text.EndsWith("+"))
        {
            multiplier = Multiplier.SpaceSeparated;
            text = text[..^1];
        }
        else if (text.EndsWith("#"))
        {
            multiplier = Multiplier.CommaSeparated;
            text = text[..^1];
        }

        if (text.Length > 2 && text[0] == '<' && text[^1] == '>')
        {
            // §5.1: <transform-list> is already a list and takes no multiplier.
            if (!DataTypes.TryGetValue(text[1..^1].ToString(), out var type)
                || (type == DataType.TransformList && multiplier != Multiplier.None))
            {
                return false;
            }

            component = new DataTypeComponent(type, multiplier);
            return true;
        }

        var ident = text.ToString();
        if (!IsIdent(ident) || IsReservedIdent(ident))
        {
            return false;
        }

        component = new IdentComponent(ident, multiplier);
        return true;
    }

    /// <summary>
    /// True when <paramref name="value"/>, with substitution functions already
    /// replaced, matches the syntax (§2.4).
    /// </summary>
    public bool Matches(IReadOnlyList<CssComponentValue> value)
    {
        if (IsUniversal)
        {
            return true;
        }

        foreach (var alternative in _alternatives)
        {
            if (alternative.Matches(value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The computed value of <paramref name="value"/>, which matches the syntax
    /// (§2.4): lengths absolute through <paramref name="context"/>, angles,
    /// times and resolutions in their canonical units, colors resolved, calc()
    /// simplified, and each list item computed. A value of the universal syntax
    /// computes to itself.
    /// </summary>
    public IReadOnlyList<CssComponentValue> Compute(IReadOnlyList<CssComponentValue> value, CssResolutionContext context)
    {
        foreach (var alternative in _alternatives)
        {
            if (alternative.Matches(value))
            {
                var text = alternative.Compute(value, context);
                return new SourcedComponentValues(new CssParser(text).ParseComponentValueList(), text);
            }
        }

        return value;
    }

    private static string Format(double value)
        => Math.Round(value, 6).ToString(CultureInfo.InvariantCulture);

    private static string AsSpecified(CssComponentValue item) => ComputedStyle.SerializeCustomProperty([item]);

    private static bool IsIdent(string text)
    {
        var tokens = new CssParser(text).ParseComponentValueList();
        return tokens.Count == 1 && tokens[0] is CssTokenValue { Token.Type: CssTokenType.Ident };
    }

    private static bool IsReservedIdent(string ident)
        => ident.Equals("inherit", StringComparison.OrdinalIgnoreCase)
            || ident.Equals("initial", StringComparison.OrdinalIgnoreCase)
            || ident.Equals("unset", StringComparison.OrdinalIgnoreCase)
            || ident.Equals("revert", StringComparison.OrdinalIgnoreCase)
            || ident.Equals("revert-layer", StringComparison.OrdinalIgnoreCase)
            || ident.Equals("default", StringComparison.OrdinalIgnoreCase);

    private enum Multiplier
    {
        None,
        SpaceSeparated,
        CommaSeparated,
    }

    private enum DataType
    {
        Length,
        Number,
        Percentage,
        LengthPercentage,
        Color,
        Image,
        Url,
        Integer,
        Angle,
        Time,
        Resolution,
        TransformFunction,
        CustomIdent,
        TransformList,
        String,
    }

    private abstract class Component(Multiplier multiplier)
    {
        public bool Matches(IReadOnlyList<CssComponentValue> value)
        {
            var items = new List<CssComponentValue>(value.Count);
            foreach (var item in value)
            {
                if (item is not CssTokenValue { Token.Type: CssTokenType.Whitespace })
                {
                    items.Add(item);
                }
            }

            if (items.Count == 0)
            {
                return false;
            }

            switch (multiplier)
            {
                case Multiplier.CommaSeparated:
                    // Items alternate between a value and a comma.
                    if (items.Count % 2 == 0)
                    {
                        return false;
                    }

                    for (var i = 0; i < items.Count; i++)
                    {
                        var isComma = items[i] is CssTokenValue { Token.Type: CssTokenType.Comma };
                        if (isComma != (i % 2 == 1) || (!isComma && !MatchesOne(items[i])))
                        {
                            return false;
                        }
                    }

                    return true;

                case Multiplier.SpaceSeparated:
                    return items.TrueForAll(MatchesOne);

                default:
                    return MatchesWhole(items);
            }
        }

        protected virtual bool MatchesWhole(List<CssComponentValue> items) => items.Count == 1 && MatchesOne(items[0]);

        protected abstract bool MatchesOne(CssComponentValue item);

        public string Compute(IReadOnlyList<CssComponentValue> value, CssResolutionContext context)
        {
            var computed = new List<string>(value.Count);
            foreach (var item in value)
            {
                if (item is not CssTokenValue { Token.Type: CssTokenType.Whitespace or CssTokenType.Comma })
                {
                    computed.Add(ComputeOne(item, context));
                }
            }

            return string.Join(multiplier == Multiplier.CommaSeparated ? ", " : " ", computed);
        }

        protected abstract string ComputeOne(CssComponentValue item, CssResolutionContext context);
    }

    private sealed class IdentComponent(string ident, Multiplier multiplier) : Component(multiplier)
    {
        // §5.1: an ident in a syntax string matches case-sensitively.
        protected override bool MatchesOne(CssComponentValue item)
            => item is CssTokenValue { Token: { Type: CssTokenType.Ident } token }
                && string.Equals(token.Value, ident, StringComparison.Ordinal);

        protected override string ComputeOne(CssComponentValue item, CssResolutionContext context) => ident;
    }

    private sealed class DataTypeComponent(DataType type, Multiplier multiplier) : Component(multiplier)
    {
        protected override bool MatchesWhole(List<CssComponentValue> items)
            => type == DataType.TransformList
                ? items.TrueForAll(item => IsType(DataType.TransformFunction, item))
                : base.MatchesWhole(items);

        protected override bool MatchesOne(CssComponentValue item) => IsType(type, item);

        protected override string ComputeOne(CssComponentValue item, CssResolutionContext context)
        {
            if (type is DataType.CustomIdent or DataType.String or DataType.Url or DataType.Image)
            {
                return AsSpecified(item);
            }

            if (type == DataType.Integer && item is CssTokenValue { Token: { Type: CssTokenType.Number, IsInteger: true } integer })
            {
                return Format(integer.Number);
            }

            var resolved = CssCalcResolver.Resolve(CssValueParser.Parse([item]), context);
            return (type, resolved) switch
            {
                (DataType.Length or DataType.LengthPercentage, CssLength length) => Format(Px(length, context)) + "px",
                (DataType.Length or DataType.LengthPercentage, CssNumber { Value: 0 }) => "0px",
                (DataType.Integer, CssNumber number) => Format(Math.Round(number.Value, MidpointRounding.AwayFromZero)),
                (DataType.Number, CssNumber number) => Format(number.Value),
                (DataType.Percentage or DataType.LengthPercentage, CssPercentage percentage) => Format(percentage.Value) + "%",
                (DataType.Angle, CssAngle angle) => Format(angle.InDegrees) + "deg",
                (DataType.Time, CssTime time) => Format(time.InSeconds) + "s",
                (DataType.Resolution, CssResolution resolution) => Format(resolution.InDppx) + "dppx",
                (DataType.Color, CssColor color) => color.ToString(),
                (DataType.Color, CssKeyword { Name: "currentcolor" }) => "currentcolor",
                (DataType.TransformFunction or DataType.TransformList, CssFunctionValue function) => TransformFunction(item, function, context),
                _ => AsSpecified(item),
            };
        }

        private static double Px(CssLength length, CssResolutionContext context)
            => length.Unit.IsAbsolute() ? length.Unit.AbsoluteToPx(length.Value) : length.Value;

        // The function keeps its authored name; its lengths become absolute.
        private static string TransformFunction(CssComponentValue item, CssFunctionValue function, CssResolutionContext context)
        {
            var name = item is CssFunction authored ? authored.Name : function.Name;
            var arguments = function.Arguments.Select(argument => argument switch
            {
                CssLength length => Format(Px(length, context)) + "px",
                CssNumber number => Format(number.Value),
                CssPercentage percentage => Format(percentage.Value) + "%",
                CssAngle angle => Format(angle.InDegrees) + "deg",
                _ => ComputedStyle.ToCssText(argument),
            });
            return $"{name}({string.Join(", ", arguments)})";
        }

        private static bool IsType(DataType type, CssComponentValue item)
        {
            if (type == DataType.CustomIdent)
            {
                return item is CssTokenValue { Token: { Type: CssTokenType.Ident } token } && !IsReservedIdent(token.Value);
            }

            if (type == DataType.Integer && item is CssTokenValue { Token.Type: CssTokenType.Number } number)
            {
                return number.Token.IsInteger;
            }

            CssValue value;
            try
            {
                value = CssValueParser.Parse([item]);
            }
            catch (FormatException)
            {
                return false;
            }

            return type switch
            {
                DataType.Length => value is CssLength or CssNumber { Value: 0 } || IsCalc(value, NumericType.Length),
                DataType.Number or DataType.Integer => value is CssNumber || IsCalc(value, NumericType.Number),
                DataType.Percentage => value is CssPercentage || IsCalc(value, NumericType.Percentage),
                DataType.LengthPercentage => value is CssLength or CssPercentage or CssNumber { Value: 0 }
                    || IsCalc(value, NumericType.Length) || IsCalc(value, NumericType.Percentage) || IsCalc(value, NumericType.LengthPercentage),
                DataType.Angle => value is CssAngle || IsCalc(value, NumericType.Angle),
                DataType.Time => value is CssTime || IsCalc(value, NumericType.Time),
                DataType.Resolution => value is CssResolution || IsCalc(value, NumericType.Resolution),
                DataType.Color => value is CssColor or CssKeyword { Name: "currentcolor" },
                DataType.Url => value is CssUrl,
                DataType.Image => value is CssUrl || value is CssFunctionValue function && ImageFunctions.Contains(function.Name),
                DataType.String => value is CssString,
                DataType.TransformFunction => value is CssFunctionValue function && TransformFunctions.Contains(function.Name),
                _ => false,
            };
        }

        private static bool IsCalc(CssValue value, NumericType numericType)
            => value is CssCalc calc && calc.Expression.Type == numericType;
    }
}
