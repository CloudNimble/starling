// SPDX-License-Identifier: Apache-2.0
using Starling.Common.Image;
using Starling.Css.Cascade;
using Starling.Css.Values;

namespace Starling.Layout.Box;

/// <summary>The <c>list-style-position</c> of a marker (CSS Lists 3 §3.2).</summary>
public enum MarkerPosition
{
    /// <summary>The initial value: the marker hangs before the item's content edge.</summary>
    Outside,

    /// <summary>The marker leads the item's first line.</summary>
    Inside,
}

/// <summary>A bullet that Chrome paints as a shape rather than a glyph.</summary>
public enum MarkerSymbol
{
    Disc,
    Circle,
    Square,
}

/// <summary>What a list item's marker shows.</summary>
public abstract record MarkerContent
{
    private MarkerContent()
    {
    }

    public sealed record Symbol(MarkerSymbol Shape) : MarkerContent;

    public sealed record Text(string Value) : MarkerContent;

    /// <summary>A <c>list-style-image</c> drawn at <paramref name="Width"/> by <paramref name="Height"/> CSS px.</summary>
    public sealed record Image(DecodedImage Source, double Width, double Height) : MarkerContent;

    /// <summary>A gradient <c>list-style-image</c>, which has no natural size, drawn as a <paramref name="Size"/> CSS px square.</summary>
    public sealed record Gradient(CssGradient Value, double Size) : MarkerContent;
}

/// <summary>
/// The <c>::marker</c> box of a <c>display: list-item</c> box (CSS Lists 3
/// §3). It sits outside the item's child list, so block and inline layout
/// never see it; layout places it against the item's first line.
/// </summary>
public sealed class MarkerBox
{
    public MarkerBox(ComputedStyle style, MarkerPosition position, MarkerContent content)
    {
        Style = style;
        Position = position;
        Content = content;
        Label = content is MarkerContent.Text text ? new TextBox(text.Value, style) : null;
    }

    public ComputedStyle Style { get; }

    public MarkerPosition Position { get; }

    public MarkerContent Content { get; }

    /// <summary>The painted rectangle of the marker, in the item's content-box coordinates.</summary>
    public Rect Frame { get; internal set; }

    /// <summary>The text of a text marker. Its fragments are in the item's content-box coordinates.</summary>
    public TextBox? Label { get; }
}
