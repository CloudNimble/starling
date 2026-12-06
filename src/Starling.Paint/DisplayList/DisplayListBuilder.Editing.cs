// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Values;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Text;

namespace Starling.Paint.DisplayList;

public sealed partial class DisplayListBuilder
{
    // Overlaps glyph overhang past the fragment edges, such as italics and shadows.
    private const double SelectionClipOverhang = 1d;

    /// <summary>The selection, composition and caret to draw, or null to draw none.</summary>
    public EditingPaint? Editing { get; init; }

    private IReadOnlyList<TextMark>? EditingMarks(TextBox text)
        => Editing is { } editing && editing.Text.TryGetValue(text, out var marks) ? marks : null;

    /// <summary>[Spec] CSS Pseudo 4 §3.5: the selection highlight is drawn behind the text.
    /// Returns the selection mark on the fragment, if any.</summary>
    private static TextMark.Selected? EmitSelectionHighlight(IReadOnlyList<TextMark> marks, int index, TextFragment frag,
        double x, double y, DisplayList list, Matrix2D current, Rect? cull)
    {
        TextMark.Selected? found = null;
        foreach (var mark in marks)
        {
            if (mark is TextMark.Selected selected && selected.Fragment == index)
            {
                found = selected;
                if (selected.Style.Background.A > 0 && selected.Right > selected.Left)
                {
                    var bounds = new Rect(x + frag.X + selected.Left, y + frag.Y, selected.Right - selected.Left, frag.Height);
                    Emit(list, new FillRect(bounds, selected.Style.Background, FillRectPixelAlignment.Preserve), bounds, current, cull);
                }
            }
        }

        return found;
    }

    private static bool RecolorsSelection(TextMark.Selected selected, CssTextShadow shadow)
        => selected.Style.Foreground is not null
            || (selected.Style.Pseudo is { } pseudo && !ReferenceEquals(ResolveTextShadow(pseudo), shadow));

    private static Rect SelectionClipBand(TextFragment frag, double x, double y, double fontSize)
    {
        var reach = fontSize + SelectionClipOverhang;
        return new Rect(x + frag.X - reach, y + frag.Y - reach, frag.Width + 2 * reach, frag.Height + 2 * reach);
    }

    /// <summary>Draws the composition underline and the <c>text-decoration</c> that
    /// <c>::selection</c> adds, over the marked part of a fragment.</summary>
    private static void EmitMarkDecorations(IReadOnlyList<TextMark> marks, int index, TextFragment frag, double x, double y,
        double fontSize, FontSpec font, CssColor color, DisplayList list, Matrix2D current, Rect? cull)
    {
        var baselineY = y + frag.Y + frag.Baseline;
        foreach (var mark in marks)
        {
            if (mark.Fragment != index || mark.Right <= mark.Left)
            {
                continue;
            }

            var bounds = new Rect(x + frag.X + mark.Left, baselineY - fontSize, mark.Right - mark.Left, fontSize * 1.3d);
            switch (mark)
            {
                case TextMark.Composing:
                    Emit(list, Decoration(TextDecorationLines.Underline, TextDecorationStyleKind.Solid, color, 1d, 0d), bounds, current, cull);
                    break;
                case TextMark.Selected { Style.Pseudo: { } pseudo } selected
                    when ResolveDecorationLines(pseudo) is var lines && lines != TextDecorationLines.None:
                    var decorationColor = ResolveDecorationColor(pseudo, selected.Style.Foreground ?? color);
                    Emit(list, Decoration(lines, ResolveDecorationStyle(pseudo), decorationColor,
                        ResolveDecorationThickness(pseudo, fontSize), ResolveUnderlineOffset(pseudo, fontSize)), bounds, current, cull);
                    break;
            }

            DrawTextDecoration Decoration(TextDecorationLines lines, TextDecorationStyleKind style, CssColor lineColor,
                double thickness, double underlineOffset)
                => new()
                {
                    X = bounds.X,
                    Width = bounds.Width,
                    BaselineY = baselineY,
                    FontSize = fontSize,
                    Color = lineColor,
                    Lines = lines,
                    Style = style,
                    Thickness = thickness,
                    UnderlineOffset = underlineOffset,
                    Font = font,
                };
        }
    }

    private static void EmitCaret(CaretPaint caret, double x, double y, DisplayList list, Matrix2D current, Rect? cull)
    {
        var bounds = new Rect(x + caret.Bounds.X, y + caret.Bounds.Y, caret.Bounds.Width, caret.Bounds.Height);
        Emit(list, new FillRect(bounds, caret.Color, FillRectPixelAlignment.SnapToDevicePixels), bounds, current, cull);
    }

    /// <summary>The selection tint over a selected replaced box and a caret owned by a box
    /// without text, such as an empty line.</summary>
    private void EmitEditingOverlay(Box box, double frameX, double frameY, DisplayList list, Matrix2D current, Rect? cull)
    {
        var editing = Editing!;
        if (editing.Replaced.TryGetValue(box, out var selection) && selection.Background.A > 0)
        {
            var bounds = new Rect(frameX, frameY, box.Frame.Width, box.Frame.Height);
            var tint = selection.Background with { A = (byte)(selection.Background.A / 2) };
            Emit(list, new FillRect(bounds, tint, FillRectPixelAlignment.Preserve), bounds, current, cull);
        }

        if (editing.Caret is { } caret && ReferenceEquals(caret.Owner, box))
        {
            EmitCaret(caret, frameX, frameY, list, current, cull);
        }
    }
}
