// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using Starling.Css.Parser;
using Starling.Css.Tokenizer;

namespace Starling.Css.Values;

/// <summary>
/// The UA-defined environment variables of CSS Environment Variables 1 §2 that
/// Starling can give a true value. The display is rectangular and has no dynamic
/// UA interface, so every safe area inset and maximum inset is 0px. Starling
/// applies no user text scaling, so <c>preferred-text-scale</c> is 1. The
/// <c>viewport-segment-*</c> variables exist only for a viewport split into two
/// or more segments, and <c>color</c> and <c>accent-color</c> only for CSS link
/// parameters, so they are not defined.
/// </summary>
internal static class EnvironmentVariables
{
    private static readonly IReadOnlyList<CssComponentValue> ZeroPx =
        [new CssTokenValue(new CssToken(CssTokenType.Dimension, Number: 0, Unit: "px", IsInteger: true))];

    private static readonly FrozenDictionary<string, IReadOnlyList<CssComponentValue>> Scalars =
        new Dictionary<string, IReadOnlyList<CssComponentValue>>(StringComparer.Ordinal)
        {
            ["safe-area-inset-top"] = ZeroPx,
            ["safe-area-inset-right"] = ZeroPx,
            ["safe-area-inset-bottom"] = ZeroPx,
            ["safe-area-inset-left"] = ZeroPx,
            ["safe-area-max-inset-top"] = ZeroPx,
            ["safe-area-max-inset-right"] = ZeroPx,
            ["safe-area-max-inset-bottom"] = ZeroPx,
            ["safe-area-max-inset-left"] = ZeroPx,
            ["preferred-text-scale"] = [new CssTokenValue(new CssToken(CssTokenType.Number, Number: 1, IsInteger: true))],
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// Returns the tokens that replace <paramref name="reference"/>, or false when
    /// the name is unknown or its index count does not match the variable's
    /// dimensions (CSS Environment Variables 1 §3 step 1).
    /// </summary>
    internal static bool TryGetValue(CssEnvReference reference, out IReadOnlyList<CssComponentValue> value)
    {
        if (reference.IndexCount == 0 && Scalars.TryGetValue(reference.Name, out var scalar))
        {
            value = scalar;
            return true;
        }

        value = [];
        return false;
    }
}
