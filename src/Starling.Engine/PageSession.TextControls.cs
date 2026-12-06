// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;

namespace Starling.Engine;

// Pointer and caret scrolling for text controls, from the lines layout gave the control.
public sealed partial class PageSession
{
    private const double TextControlCaretWidth = 1d;

    // The textarea offset under a viewport point, from the lines layout gave it and its scroll, or null
    // for a control without lines.
    private (int Offset, CaretAffinity Affinity)? TextareaPositionAt(Element control, double x, double y)
    {
        RelayoutIfNeeded();
        var page = RequirePage();
        return TextControlGeometry.Find(page.Root, control, page.ScrollState) is { } geometry
            ? geometry.PositionAtViewportPoint(x, y)
            : null;
    }

    // The caret and value of the focused text control, to tell whether a key moved or edited it.
    private static (Element Control, int Start, int End, string Value)? TextControlCaretState(Document document)
        => document.FocusedElement is { } focused && HtmlFormControls.IsTextControl(focused)
            ? (focused, focused.SelectionStart, focused.SelectionEnd, HtmlFormControls.EditText(focused))
            : null;

    // Browsers scroll a text control to keep its caret in view when typing or a caret key moves it.
    private void RevealTextControlCaretAfter((Element Control, int Start, int End, string Value)? before)
    {
        if (TextControlCaretState(RequirePage().Document) is { } after && before is { } previous
            && ReferenceEquals(previous.Control, after.Control)
            && (previous.Start != after.Start || previous.End != after.End || !ReferenceEquals(previous.Value, after.Value)))
        {
            RelayoutIfNeeded();
            RevealTextControlCaret(after.Control);
        }
    }

    private void RevealTextControlCaret(Element control)
    {
        var page = RequirePage();
        if (TextControlGeometry.Find(page.Root, control, page.ScrollState) is not { } geometry)
        {
            return;
        }

        var collapsed = control.SelectionStart == control.SelectionEnd;
        var focus = control.SelectionDirection == "backward" ? control.SelectionStart : control.SelectionEnd;
        var affinity = collapsed ? HtmlFormControls.SelectionAffinity(control) : CaretAffinity.Downstream;
        var (x, y) = geometry.ScrollToShow(focus, affinity, TextControlCaretWidth);
        if ((x, y) != geometry.Scroll)
        {
            page.ScrollState.Write(control, x, y);
        }
    }
}
