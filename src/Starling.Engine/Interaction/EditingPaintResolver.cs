// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cascade;
using Starling.Css.Properties;
using Starling.Css.Selectors;
using Starling.Css.Values;
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Layout.Box;
using Starling.Paint.DisplayList;
using PaintRect = Starling.Layout.Rect;

namespace Starling.Engine;

/// <summary>Resolves the document selection, the active composition and the caret to the boxes
/// and fragment extents the painter marks.</summary>
internal sealed class EditingPaintResolver
{
    private const double CaretWidth = 1d;

    // [Spec] CSS Pseudo 4 §3.6 leaves the default highlight colors to the user agent.
    private static readonly SelectionStyle DefaultSelection = new(new CssColor(30, 144, 255, 102), null, null);

    // The default highlight while the page does not have focus: grey, as in Chrome and Firefox.
    private static readonly SelectionStyle InactiveSelection = new(new CssColor(200, 200, 200, 153), null, null);

    private readonly StyleEngine _style;
    private readonly SelectionStyle _default;
    private readonly Dictionary<Element, SelectionStyle> _styles = new(ReferenceEqualityComparer.Instance);

    private EditingPaintResolver(StyleEngine style, SelectionStyle defaultStyle)
    {
        _style = style;
        _default = defaultStyle;
    }

    /// <summary>The marks to paint, or null when there is no selection, composition or visible caret.
    /// <paramref name="controlScrollX"/> is the focused text control's scroll from the last frame.</summary>
    public static EditingPaint? Resolve(BlockBox root, Document document, StyleEngine style, bool caretVisible, double controlScrollX)
    {
        var resolver = new EditingPaintResolver(style, HtmlFocus.HasFocus(document) ? DefaultSelection : InactiveSelection);
        var text = new Dictionary<TextBox, IReadOnlyList<TextMark>>(ReferenceEqualityComparer.Instance);
        var replaced = new Dictionary<Box, SelectionStyle>(ReferenceEqualityComparer.Instance);
        CaretPaint? caret = null;
        ControlTextScroll? scroll = null;

        var selection = document.Selection;
        var range = selection.RangeCount == 0 ? null : selection.GetRangeAt(0);
        var composition = document.Editor.CompositionRange;
        var host = range is { Collapsed: true } && caretVisible && composition is null ? EditingHost.ForInput(document) : null;
        if ((range is { Collapsed: false } || host is not null || composition is not null))
        {
            var geometry = new CaretGeometry(root);
            if (range is { Collapsed: false })
            {
                resolver.MarkSelection(geometry, range, text);
                resolver.MarkReplaced(root, range, replaced);
            }

            if (composition is not null)
            {
                MarkComposition(geometry, composition, text);
            }

            if (host is not null && selection.FocusNode is { } focus
                && geometry.Locate(new DomPoint(focus, selection.FocusOffset), document.Editor.FocusAffinity) is { } located)
            {
                var rect = located.Rect;
                caret = new CaretPaint(located.Owner,
                    new PaintRect(rect.X - located.OwnerX, rect.Y - located.OwnerY, CaretWidth, rect.Height),
                    CaretColor(located.Owner.Style));
            }
        }

        if (document.FocusedElement is { } focused && HtmlFormControls.IsTextControl(focused)
            && CaretGeometry.FindControl(root, focused) is { } control)
        {
            resolver.MarkControl(focused, control, caretVisible, controlScrollX, text, ref caret, ref scroll);
        }

        return text.Count == 0 && replaced.Count == 0 && caret is null && scroll is null
            ? null
            : new EditingPaint { Text = text, Replaced = replaced, Caret = caret, ControlScroll = scroll };
    }

    /// <summary>The selection or caret of a focused text control. Its text scrolls so the
    /// selection's focus stays inside the content box, as in Chrome and Firefox.</summary>
    private void MarkControl(Element element, CaretGeometry.ControlText control, bool caretVisible, double previousScrollX,
        Dictionary<TextBox, IReadOnlyList<TextMark>> marks, ref CaretPaint? caret, ref ControlTextScroll? scroll)
    {
        var start = element.SelectionStart;
        var end = element.SelectionEnd;
        if (control.PlacedValue(0) is not { } value || control.Value is not { } run)
        {
            if (caretVisible && start == end)
            {
                var left = control.Control.Border.Left + control.Control.Padding.Left;
                var top = control.Control.Border.Top + control.Control.Padding.Top;
                caret = new CaretPaint(control.Control, new PaintRect(left, top, CaretWidth, control.ContentHeight), CaretColor(control.Control.Style));
            }

            return;
        }

        var fragment = run.Box.Fragments[0];
        var focusOffset = string.Equals(element.SelectionDirection, "backward", StringComparison.Ordinal) ? start : end;
        var focusX = XAt(value, focusOffset);
        var width = control.ContentWidth;
        var scrollX = previousScrollX;
        if (focusX - scrollX < 0)
        {
            scrollX = focusX;
        }
        else if (focusX + CaretWidth - scrollX > width)
        {
            scrollX = focusX + CaretWidth - width;
        }

        scrollX = Math.Clamp(scrollX, 0, Math.Max(0, value.Width + CaretWidth - width));
        scroll = new ControlTextScroll(run.Box, scrollX,
            new PaintRect(control.ContentLeft - run.OriginX, control.ContentTop - run.OriginY, width, control.ContentHeight));

        if (start < end)
        {
            var left = XAt(value, start);
            var right = XAt(value, end);
            if (right > left)
            {
                Add(marks, run, new TextMark.Selected(0, left, right, StyleFor(element)));
            }
        }
        else if (caretVisible)
        {
            caret = new CaretPaint(run.Box, new PaintRect(fragment.X + focusX, fragment.Y, CaretWidth, fragment.Height), CaretColor(run.Box.Style));
        }
    }

    private static double XAt(BoxHitTester.PlacedFragment value, int offset)
        => SelectionModel.XAt(value, Math.Clamp(offset, 0, value.Text.Length));

    /// <summary>[Spec] CSS UI 4 §6.2: <c>caret-color: auto</c> is <c>currentcolor</c>.</summary>
    private static CssColor CaretColor(ComputedStyle? style)
        => style?.Get(PropertyId.CaretColor) as CssColor ?? style?.GetColor(PropertyId.Color) ?? CssColor.Black;

    private void MarkSelection(CaretGeometry geometry, DomRange range, Dictionary<TextBox, IReadOnlyList<TextMark>> marks)
    {
        foreach (var placed in geometry.Fragments)
        {
            if (!range.IntersectsNode(placed.Text))
            {
                continue;
            }

            var start = ReferenceEquals(range.StartContainer, placed.Text) ? range.StartOffset : 0;
            var end = ReferenceEquals(range.EndContainer, placed.Text) ? range.EndOffset : placed.Text.Length;
            if (Extent(placed, start, end) is { } extent && placed.Text.ParentElement is { } parent)
            {
                Add(marks, placed.Run, new TextMark.Selected(placed.Run.Index, extent.Left, extent.Right, StyleFor(parent)));
            }
        }
    }

    private static void MarkComposition(CaretGeometry geometry, StaticRange composition, Dictionary<TextBox, IReadOnlyList<TextMark>> marks)
    {
        foreach (var placed in geometry.Fragments)
        {
            // An editing host composes inside one text node.
            if (!ReferenceEquals(composition.StartContainer, placed.Text))
            {
                continue;
            }

            var end = ReferenceEquals(composition.EndContainer, placed.Text) ? composition.EndOffset : placed.Text.Length;
            if (Extent(placed, composition.StartOffset, end) is { } extent)
            {
                Add(marks, placed.Run, new TextMark.Composing(placed.Run.Index, extent.Left, extent.Right));
            }
        }
    }

    /// <summary>The pen extent within a fragment of the DOM offsets [<paramref name="start"/>,
    /// <paramref name="end"/>) of its text node, or null when they miss the fragment.</summary>
    private static (double Left, double Right)? Extent(CaretGeometry.Placed placed, int start, int end)
    {
        var from = Math.Max(start, placed.DomStart);
        var to = Math.Min(end, placed.DomEnd);
        if (from >= to)
        {
            return null;
        }

        var bounds = SelectionModel.SubFragmentBounds(placed.Fragment, placed.CharOffset(from), placed.CharOffset(to));
        return bounds.Right > bounds.Left ? bounds : null;
    }

    private static void Add(Dictionary<TextBox, IReadOnlyList<TextMark>> marks, CaretGeometry.RunFragment run, TextMark mark)
    {
        if (marks.TryGetValue(run.Box, out var existing))
        {
            ((List<TextMark>)existing).Add(mark);
        }
        else
        {
            marks.Add(run.Box, new List<TextMark> { mark });
        }
    }

    // A replaced element is selected when the range holds the whole element.
    private void MarkReplaced(Box box, DomRange range, Dictionary<Box, SelectionStyle> replaced)
    {
        if (box.Kind == BoxKind.Replaced && box.Element is { ParentNode: { } parent } element)
        {
            var index = DomRange.IndexOf(element);
            if (range.IsPointInRange(parent, index) && range.IsPointInRange(parent, index + 1))
            {
                replaced[box] = StyleFor(element);
            }

            return;
        }

        foreach (var child in box.Children)
        {
            MarkReplaced(child, range, replaced);
        }
    }

    /// <summary>The <c>::selection</c> style of the nearest ancestor-or-self that an author rule
    /// styles, or the default highlight when none does.</summary>
    private SelectionStyle StyleFor(Element element)
    {
        if (_styles.TryGetValue(element, out var cached))
        {
            return cached;
        }

        SelectionStyle resolved;
        if (_style.HasAuthorPseudoElementRule(element, PseudoElement.Selection))
        {
            var pseudo = _style.ComputePseudoElement(element, PseudoElement.Selection, _style.Compute(element))!;
            resolved = new SelectionStyle(pseudo.GetColor(PropertyId.BackgroundColor), pseudo.GetColor(PropertyId.Color), pseudo);
        }
        else
        {
            resolved = element.ParentElement is { } parent ? StyleFor(parent) : _default;
        }

        _styles[element] = resolved;
        return resolved;
    }
}
