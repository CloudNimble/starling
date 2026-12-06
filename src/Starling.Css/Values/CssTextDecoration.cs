// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Values;

/// <summary>The lines CSS Text Decoration 3 §2.1 <c>text-decoration-line</c> draws.</summary>
[Flags]
public enum TextDecorationLine
{
    None = 0,
    Underline = 1 << 0,
    Overline = 1 << 1,
    LineThrough = 1 << 2,
}

/// <summary>Reads <c>text-decoration-line</c> values.</summary>
public static class CssTextDecoration
{
    /// <summary>The lines a keyword or keyword list names; other values name none.</summary>
    public static TextDecorationLine Lines(CssValue? value)
    {
        switch (value)
        {
            case CssKeyword keyword:
                return Line(keyword.Name);
            case CssValueList list:
                var lines = TextDecorationLine.None;
                foreach (var item in list.Values)
                {
                    if (item is CssKeyword name)
                    {
                        lines |= Line(name.Name);
                    }
                }

                return lines;
            default:
                return TextDecorationLine.None;
        }
    }

    private static TextDecorationLine Line(string name)
        => name.Equals("underline", StringComparison.OrdinalIgnoreCase) ? TextDecorationLine.Underline
            : name.Equals("overline", StringComparison.OrdinalIgnoreCase) ? TextDecorationLine.Overline
            : name.Equals("line-through", StringComparison.OrdinalIgnoreCase) ? TextDecorationLine.LineThrough
            : TextDecorationLine.None;
}
