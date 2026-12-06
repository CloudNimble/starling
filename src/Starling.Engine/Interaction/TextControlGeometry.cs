// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Layout;
using Starling.Layout.Box;
using Starling.Layout.Scroll;

namespace Starling.Engine;

/// <summary>A laid-out text control and its scroll offset: maps its <see cref="TextControlLines"/>
/// between value offsets, the control's border box and the viewport. Paint, pointer input,
/// caret movement and caret scrolling all read the control through this.</summary>
internal sealed class TextControlGeometry
{
    private readonly ScrollStateStore? _scroll;

    private TextControlGeometry(Box box, TextControlLayout layout, ScrollStateStore? scroll)
    {
        Box = box;
        Layout = layout;
        _scroll = scroll;
    }

    public Box Box { get; }

    public TextControlLayout Layout { get; }

    public TextControlLines Lines => Layout.Lines;

    public Element Control => Box.Element!;

    /// <summary>The control's scroll offset.</summary>
    public (double X, double Y) Scroll => _scroll?.GetOffset(Control) ?? (0, 0);

    /// <summary>The height of the content box, the part of the lines a page of scrolling shows.</summary>
    public double VisibleHeight => Math.Max(0, Box.Frame.Height - Box.Border.Vertical - Box.Padding.Vertical);

    private double VisibleWidth => Math.Max(0, Box.Frame.Width - Box.Border.Horizontal - Box.Padding.Horizontal);

    /// <summary>The laid-out text control box of <paramref name="control"/> in the tree under
    /// <paramref name="root"/>, or null when it has none.</summary>
    public static TextControlGeometry? Find(Box root, Element control, ScrollStateStore? scroll)
    {
        var pending = new Stack<Box>();
        pending.Push(root);
        while (pending.TryPop(out var box))
        {
            if (ReferenceEquals(box.Element, control))
            {
                return box.TextControl is { } layout ? new TextControlGeometry(box, layout, scroll) : null;
            }

            for (var i = box.Children.Count - 1; i >= 0; i--)
            {
                pending.Push(box.Children[i]);
            }
        }

        return null;
    }

    /// <summary>The caret at <paramref name="offset"/> relative to the control's border-box
    /// origin, with the scroll offset applied.</summary>
    public Rect CaretInBorderBox(int offset, CaretAffinity affinity, double width)
    {
        var caret = Lines.CaretRect(offset, affinity);
        var (scrollX, scrollY) = Scroll;
        return new Rect(ContentLeft + caret.X - scrollX, ContentTop + caret.Y - scrollY, width, caret.Height);
    }

    /// <summary>The caret position under the viewport point (<paramref name="x"/>,
    /// <paramref name="y"/>), or null when the control is seen edge-on there.</summary>
    public (int Offset, CaretAffinity Affinity)? PositionAtViewportPoint(double x, double y)
    {
        if (!new BoxGeometry(_scroll).ToViewport(Box).TryMapBack(x, y, out var localX, out var localY))
        {
            return null;
        }

        var (scrollX, scrollY) = Scroll;
        return Lines.PositionAt(localX - ContentLeft + scrollX, localY - ContentTop + scrollY);
    }

    /// <summary>The scroll offset that brings the caret at <paramref name="offset"/> into the
    /// content box with the least movement.</summary>
    public (double X, double Y) ScrollToShow(int offset, CaretAffinity affinity, double caretWidth)
    {
        var caret = Lines.CaretRect(offset, affinity);
        var (x, y) = Scroll;
        y = Reveal(y, caret.Y, caret.Bottom, VisibleHeight);
        x = Reveal(x, caret.X, caret.X + caretWidth, VisibleWidth);
        return (x, y);

        static double Reveal(double position, double start, double end, double size)
        {
            if (end > position + size)
            {
                position = end - size;
            }

            return Math.Max(0, Math.Min(position, start));
        }
    }

    private double ContentLeft => Box.Border.Left + Box.Padding.Left;

    private double ContentTop => Box.Border.Top + Box.Padding.Top;
}
