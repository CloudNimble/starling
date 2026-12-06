// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Values;
using Starling.Layout;
using Starling.Layout.Box;

namespace Starling.Paint.DisplayList;

/// <summary>What the painter draws for selection and editing on top of a laid-out tree: the
/// selection highlight, the input-method composition underline and the text caret. The engine
/// resolves DOM positions to boxes and fragment extents; the painter draws them in the tree walk,
/// so each mark rides its box's clips, scroll offsets and transforms.</summary>
public sealed class EditingPaint
{
    /// <summary>Marks on text runs, keyed by the run.</summary>
    public required IReadOnlyDictionary<TextBox, IReadOnlyList<TextMark>> Text { get; init; }

    /// <summary>Selected replaced boxes, such as images, with the selection style over each.</summary>
    public required IReadOnlyDictionary<Box, SelectionStyle> Replaced { get; init; }

    /// <summary>The caret to draw, or null when none is visible.</summary>
    public required CaretPaint? Caret { get; init; }

    /// <summary>The value run of a focused text control, scrolled and clipped to its content box.</summary>
    public required ControlTextScroll? ControlScroll { get; init; }
}

/// <summary>A text control's value run drawn shifted left by <see cref="ScrollX"/> and clipped to
/// <see cref="Clip"/>, which is relative to the run's border-box origin.</summary>
public sealed record ControlTextScroll(TextBox Value, double ScrollX, Rect Clip);

/// <summary>A mark on part of one fragment of a text run. <see cref="Left"/> and
/// <see cref="Right"/> are pen offsets in CSS pixels from the fragment's left edge.</summary>
public abstract record TextMark(int Fragment, double Left, double Right)
{
    /// <summary>Selected text: the highlight behind it and its selection style.</summary>
    public sealed record Selected(int Fragment, double Left, double Right, SelectionStyle Style) : TextMark(Fragment, Left, Right);

    /// <summary>Text of an active input-method composition, underlined.</summary>
    public sealed record Composing(int Fragment, double Left, double Right) : TextMark(Fragment, Left, Right);
}

/// <summary>The resolved <c>::selection</c> style of selected content. A null
/// <see cref="Foreground"/> keeps the text's own color. <see cref="Pseudo"/> is the author's
/// <c>::selection</c> style, whose <c>text-decoration</c> and <c>text-shadow</c> apply to the
/// selected text, or null for the user agent's default highlight.</summary>
public sealed record SelectionStyle(CssColor Background, CssColor? Foreground, ComputedStyle? Pseudo);

/// <summary>The text caret. <see cref="Bounds"/> is relative to <see cref="Owner"/>'s border-box
/// origin, the origin its text fragments use.</summary>
public sealed record CaretPaint(Box Owner, Rect Bounds, CssColor Color);
