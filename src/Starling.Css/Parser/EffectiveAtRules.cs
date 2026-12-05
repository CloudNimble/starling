// SPDX-License-Identifier: Apache-2.0
using Starling.Css.FontFace;
using Starling.Css.Media;

namespace Starling.Css.Parser;

/// <summary>The at-rules that define names for a whole document, such as
/// <c>@keyframes</c>, <c>@counter-style</c> and <c>@property</c>: those at a
/// sheet's top level and those of its imported sheets whose import
/// conditions hold.</summary>
internal static class EffectiveAtRules
{
    public static IEnumerable<AtRule> Of(StyleSheet sheet, MediaContext media)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(media);

        // An explicit stack: import chains nest up to the loader's depth cap.
        var stack = new Stack<IEnumerator<CssRule>>();
        stack.Push(sheet.Rules.GetEnumerator());
        while (stack.Count > 0)
        {
            var rules = stack.Peek();
            if (!rules.MoveNext())
            {
                stack.Pop().Dispose();
                continue;
            }

            if (rules.Current is not AtRule atRule)
            {
                continue;
            }

            if (!atRule.FromImport)
            {
                yield return atRule;
            }
            else if (FontFaceParser.AppliesFontFaces(atRule, media))
            {
                stack.Push(atRule.Rules.GetEnumerator());
            }
        }
    }
}
