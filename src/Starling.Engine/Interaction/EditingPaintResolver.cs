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

        if (document.FocusedElement is { } focused && HtmlFormControls.IsTextControl(focused))
        {
            if (TextControlGeometry.Find(root, focused, scroll: null) is { } textarea)
            {
                resolver.MarkTextarea(textarea, caretVisible, text, ref caret);
            }
            else if (ControlTextLayout.Find(root, focused) is { } control)
            {
                resolver.MarkControl(focused, control, caretVisible, controlScrollX, text, ref caret, ref scroll);
            }
        }

        return text.Count == 0 && replaced.Count == 0 && caret is null && scroll is null
            ? null
            : new EditingPaint { Text = text, Replaced = replaced, Caret = caret, ControlScroll = scroll };
    }

    /// <summary>The selection and caret of a focused textarea, drawn on the lines layout gave its value.
    /// The textarea scrolls as a box, so its text needs no scroll of its own.</summary>
    private void MarkTextarea(TextControlGeometry control, bool caretVisible, Dictionary<TextBox, IReadOnlyList<TextMark>> marks,
        ref CaretPaint? caret)
    {
        var element = control.Control;
        var layout = control.Layout;
        var lines = control.Lines;
        var run = layout.Text;
        var length = HtmlFormControls.EditText(element).Length;
        var start = Math.Clamp(element.SelectionStart, 0, length);
        var end = Math.Clamp(element.SelectionEnd, start, length);
        if (start < end && !layout.ShowsPlaceholder)
        {
            var selected = new List<TextMark>();
            var style = StyleFor(element);
            for (var i = 0; i < run.Fragments.Count; i++)
            {
                var (fragmentStart, fragmentEnd) = layout.FragmentRange(i);
                var from = Math.Max(start, fragmentStart);
                var to = Math.Min(end, fragmentEnd);
                if (from >= to)
                {
                    continue;
                }

                var fragment = run.Fragments[i];
                var line = lines.Lines[lines.LineIndexAt(fragment.Y)];
                var right = to == fragmentEnd ? fragment.Width : line.XOf(to) - fragment.X;
                selected.Add(new TextMark.Selected(i, line.XOf(from) - fragment.X, right, style));
            }

            if (selected.Count > 0)
            {
                marks[run] = selected;
            }
        }
        else if (start == end && caretVisible)
        {
            var rect = lines.CaretRect(start, HtmlFormControls.SelectionAffinity(element));
            caret = new CaretPaint(run, new PaintRect(rect.X - run.Frame.X, rect.Y - run.Frame.Y, CaretWidth, rect.Height),
                CaretColor(control.Box.Style));
        }
    }

    /// <summary>The selection or caret of a focused text control. Its text scrolls so the
    /// selection's focus stays inside the content box, as in Chrome and Firefox.</summary>
    private void MarkControl(Element element, ControlTextLayout control, bool caretVisible, double previousScrollX,
        Dictionary<TextBox, IReadOnlyList<TextMark>> marks, ref CaretPaint? caret, ref ControlTextScroll? scroll)
    {
        var start = element.SelectionStart;
        var end = element.SelectionEnd;
        if (control.Lines.Count == 0)
        {
            if (caretVisible && start == end)
            {
                var left = control.Control.Border.Left + control.Control.Padding.Left;
                var top = control.Control.Border.Top + control.Control.Padding.Top;
                caret = new CaretPaint(control.Control, new PaintRect(left, top, CaretWidth, control.ContentHeight), CaretColor(control.Control.Style));
            }

            return;
        }

        var focusOffset = string.Equals(element.SelectionDirection, "backward", StringComparison.Ordinal) ? start : end;
        var focus = control.CaretRect(focusOffset, 0);
        var focusX = focus.X - control.ContentLeft;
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

        var run = control.Lines[0].Run;
        scrollX = Math.Clamp(scrollX, 0, Math.Max(0, control.Lines[0].Placed.X - control.ContentLeft + control.ContentExtent + CaretWidth - width));
        scroll = new ControlTextScroll(run.Box, scrollX);

        if (start < end)
        {
            var style = StyleFor(element);
            foreach (var (line, left, right) in control.Spans(start, end))
            {
                if (right > left)
                {
                    Add(marks, line.Run, new TextMark.Selected(line.Run.Index, left, right, style));
                }
            }
        }
        else if (caretVisible)
        {
            caret = new CaretPaint(run.Box, new PaintRect(focus.X - run.OriginX, focus.Y - run.OriginY, CaretWidth, focus.Height),
                CaretColor(run.Box.Style));
        }
    }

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
