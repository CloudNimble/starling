// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Parser;
using Starling.Css.Properties;
using Starling.Css.Values;

namespace Starling.Css.Tests;

/// <summary>[Spec] CSS Cascade 5 §7.3: a CSS-wide keyword on a shorthand sets each of its longhands to
/// that keyword, so a reset's <c>font: inherit</c> replaces every font longhand an earlier rule set.</summary>
[TestClass]
public sealed class ShorthandCssWideKeywordTests
{
    [TestMethod]
    [DataRow("inherit")]
    [DataRow("initial")]
    [DataRow("unset")]
    [DataRow("revert")]
    [DataRow("revert-layer")]
    public void Every_shorthand_sets_each_longhand_to_a_css_wide_keyword(string keyword)
    {
        var failures = new List<string>();
        foreach (var name in PropertyRegistry.SupportedNames.Where(n => PropertyRegistry.Unalias(n) == n))
        {
            if (!PropertyRegistry.TryGetLonghands(name, out var longhands))
            {
                continue;
            }

            var sheet = new CssParser($"x {{ {name}: {keyword} }}").ParseStyleSheet(StyleOrigin.Author);
            var declarations = PropertyRegistry.Parse(((StyleRule)sheet.Rules[0]).Declarations[0]).ToList();
            var set = declarations.Where(d => d.Value is CssKeyword k && k.Name == keyword).Select(d => d.Id).ToHashSet();
            if (!longhands.All(set.Contains))
            {
                failures.Add(name);
            }
        }

        failures.Should().BeEmpty(string.Join(",", failures));
    }
}
