// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;

namespace Starling.Engine;

// Pointer and caret scrolling for text controls, from the lines layout gave the control.
public sealed partial class PageSession
{
    private const double TextControlCaretWidth = 1d;

    // A primary press over a laid-out text control that has focus puts the caret at the offset
    // under the pointer.
    private void PlaceTextControlCaret(Element control, double x, double y)
    {
        var page = RequirePage();
        if (!ReferenceEquals(page.Document.FocusedElement, control))
        {
            return;
        }

        RelayoutIfNeeded();
        if (!ReferenceEquals(Target(Hit(x, y).Box), control)
            || TextControlGeometry.Find(page.Root, control, page.ScrollState) is not { } geometry
            || geometry.PositionAtViewportPoint(x, y) is not { } position)
        {
            return;
        }

        HtmlFormControls.CollapseSelectionFromUser(control, position.Offset, position.Affinity);
        RevealTextControlCaret(control);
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
