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

    private readonly StyleEngine _style;
    private readonly Dictionary<Element, SelectionStyle> _styles = new(ReferenceEqualityComparer.Instance);

    private EditingPaintResolver(StyleEngine style)
    {
        _style = style;
    }

    /// <summary>The marks to paint, or null when there is no selection, composition or visible caret.</summary>
    public static EditingPaint? Resolve(BlockBox root, Document document, StyleEngine style, bool caretVisible)
    {
        if (document.FocusedElement is { } focused && HtmlFormControls.IsTextControl(focused)
            && TextControlGeometry.Find(root, focused, scroll: null) is { } control)
        {
            return new EditingPaintResolver(style).ResolveTextControl(control, caretVisible);
        }

        var selection = document.Selection;
        if (selection.RangeCount == 0)
        {
            return null;
        }

        var range = selection.GetRangeAt(0);
        var composition = document.Editor.CompositionRange;
        var host = range.Collapsed && caretVisible && composition is null ? EditingHost.ForInput(document) : null;
        if (range.Collapsed && host is null && composition is null)
        {
            return null;
        }

        var geometry = new CaretGeometry(root);
        var resolver = new EditingPaintResolver(style);
        var text = new Dictionary<TextBox, IReadOnlyList<TextMark>>(ReferenceEqualityComparer.Instance);
        var replaced = new Dictionary<Box, SelectionStyle>(ReferenceEqualityComparer.Instance);
        if (!range.Collapsed)
        {
            resolver.MarkSelection(geometry, range, text);
            resolver.MarkReplaced(root, range, replaced);
        }

        if (composition is not null)
        {
            MarkComposition(geometry, composition, text);
        }

        CaretPaint? caret = null;
        if (host is not null && selection.FocusNode is { } focus
            && geometry.Locate(new DomPoint(focus, selection.FocusOffset), document.Editor.FocusAffinity) is { } located)
        {
            var rect = located.Rect;
            caret = new CaretPaint(located.Owner,
                new PaintRect(rect.X - located.OwnerX, rect.Y - located.OwnerY, CaretWidth, rect.Height),
                CaretColor(located.Owner.Style));
        }

        return text.Count == 0 && replaced.Count == 0 && caret is null
            ? null
            : new EditingPaint { Text = text, Replaced = replaced, Caret = caret };
    }

    /// <summary>A focused text control draws its own selection and caret on the lines of its value.</summary>
    private EditingPaint? ResolveTextControl(TextControlGeometry control, bool caretVisible)
    {
        var element = control.Control;
        var layout = control.Layout;
        var lines = control.Lines;
        var run = layout.Text;
        var length = HtmlFormControls.EditText(element).Length;
        var start = Math.Clamp(element.SelectionStart, 0, length);
        var end = Math.Clamp(element.SelectionEnd, start, length);
        var text = new Dictionary<TextBox, IReadOnlyList<TextMark>>(ReferenceEqualityComparer.Instance);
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
                text.Add(run, selected);
            }
        }

        CaretPaint? caret = null;
        if (start == end && caretVisible)
        {
            var rect = lines.CaretRect(start, HtmlFormControls.SelectionAffinity(element));
            caret = new CaretPaint(run, new PaintRect(rect.X - run.Frame.X, rect.Y - run.Frame.Y, CaretWidth, rect.Height),
                CaretColor(control.Box.Style));
        }

        return text.Count == 0 && caret is null
            ? null
            : new EditingPaint { Text = text, Replaced = new Dictionary<Box, SelectionStyle>(), Caret = caret };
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
            resolved = element.ParentElement is { } parent ? StyleFor(parent) : DefaultSelection;
        }

        _styles[element] = resolved;
        return resolved;
    }
}
