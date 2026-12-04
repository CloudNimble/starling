// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Properties;
using Starling.Css.Values;
using Starling.Html;
using Starling.Spec;

namespace Starling.Paint.Tests;

/// <summary>
/// The host's default font size is a user preference: it sets the root font
/// size, and author rules on the root or body override it.
/// </summary>
[TestClass]
[Spec("css-fonts-4", "https://www.w3.org/TR/css-fonts-4/", "#valdef-font-size-medium")]
public sealed class DefaultFontSizeTests
{
    [TestMethod]
    [DataRow("", 32d)]
    [DataRow("html { font-size: 20px }", 20d)]
    [DataRow("body { font-size: 12px }", 12d)]
    public void Body_font_size_comes_from_the_default_unless_the_author_sets_it(string css, double expectedPx)
    {
        var doc = HtmlParser.Parse($"<html><head><style>{css}</style></head><body>hi</body></html>");
        var (_, style) = new Painter().LayoutDocumentWithStyle(
            doc, new Starling.Layout.Size(200, 100), defaultFontSize: 32f);

        var body = doc.GetElementsByTagName("body").Single();
        style.Compute(body).Get(PropertyId.FontSize).Should().Be(new CssLength(expectedPx, CssLengthUnit.Px));
    }
}
