// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;

namespace Starling.Engine;

// Pointer input and caret geometry for editing hosts. Key input reaches hosts through
// HtmlKeyboard; the editing itself lives in Starling.Dom.
public sealed partial class PageSession
{
    // A primary press in editable content focuses its editing host. When the pointer is over the
    // host, the caret goes to the text position under it; a press aimed by selector has no such
    // point and keeps the caret that focus placed.
    private void PlaceCaretFromPointer(Element target, double x, double y)
    {
        var document = RequirePage().Document;
        if (HtmlFormControls.IsTextControl(target))
        {
            if (!PlaceTextareaCaret(target, x, y))
            {
                PlaceControlCaretFromPointer(target, x, y);
            }

            return;
        }

        if (EditingHost.Of(target) is not { } host)
        {
            return;
        }

        if (host.ParentNode is not Document && (document.FocusedElement is not { } focused || !host.Contains(focused)))
        {
            HtmlFocus.FocusFromUser(host, FocusTrigger.Pointer);
        }

        if (Target(Hit(x, y).Box) is not { } under || !ReferenceEquals(EditingHost.Of(under), host))
        {
            return;
        }

        var scroll = RequirePage().ScrollState.Root;
        if (CurrentCaretLayout().GetPositionFromPoint(host, x + scroll.OffsetX, y + scroll.OffsetY) is { } position)
        {
            document.Editor.CollapseTo(host, position);
        }
    }

    // A press in a focused text control collapses its selection at the character boundary nearest
    // the pointer, measured on the value as the last frame scrolled it.
    private void PlaceControlCaretFromPointer(Element control, double x, double y)
    {
        if (!ReferenceEquals(RequirePage().Document.FocusedElement, control))
        {
            return;
        }

        RelayoutIfNeeded();
        var page = RequirePage();
        var scroll = page.ScrollState.Root;
        if (CaretGeometry.FindControl(page.Root, control) is not { } found
            || found.PlacedValue(ControlScrollX(control)) is not { } value)
        {
            return;
        }

        var caret = SelectionModel.CaretFromPoint([value], x + scroll.OffsetX, value.Y + value.Height / 2);
        if (caret.IsValid)
        {
            HtmlFormControls.SetSelectionRange(control, caret.CharOffset, caret.CharOffset, "none");
        }
    }

    private ICaretLayout CurrentCaretLayout()
    {
        RelayoutIfNeeded();
        return new CaretGeometry(RequirePage().Root);
    }
}
