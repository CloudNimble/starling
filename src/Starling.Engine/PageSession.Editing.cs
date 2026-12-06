// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Dom.Editing;

namespace Starling.Engine;

// Routes host input to the editing host that holds the caret. The editing itself lives in
// Starling.Dom, shared with execCommand and Selection.modify().
public sealed partial class PageSession
{
    // Inserts a typed character into the editing host that takes input. False when no host
    // takes input.
    private bool TypeIntoEditingHost(string character)
    {
        var document = RequirePage().Document;
        if (EditingHost.ForInput(document) is not { } host)
        {
            return false;
        }

        document.Editor.Perform(host, new EditAction.InsertText(character), EditOrigin.User, Dispatch);
        return true;
    }

    // Runs the default action of a key in the editing host that takes input. False when no host
    // takes input or editing ignores the key.
    private bool PressInEditingHost(string key, bool shift, bool ctrl, bool alt, bool meta)
    {
        var document = RequirePage().Document;
        if (EditingHost.ForInput(document) is not { } host || EditingKey.Interpret(key, shift, ctrl, alt, meta) is not { } command)
        {
            return false;
        }

        var layout = command is EditingKey.Move { Granularity: CaretGranularity.Line or CaretGranularity.LineBoundary }
            ? CurrentCaretLayout()
            : null;
        document.Editor.HandleKey(host, command, layout, Dispatch);
        return true;
    }

    // A primary press in editable content focuses its editing host. When the pointer is over the
    // host, the caret goes to the text position under it; a press aimed by selector has no such
    // point and keeps the caret that focus placed.
    private void PlaceCaretFromPointer(Element target, double x, double y)
    {
        var document = RequirePage().Document;
        if (EditingHost.Of(target) is not { } host)
        {
            return;
        }

        if (host.ParentNode is not Document && (document.FocusedElement is not { } focused || !host.Contains(focused)))
        {
            Focus(host);
        }

        if (Target(Hit(x, y).Box) is not { } under || !ReferenceEquals(EditingHost.Of(under), host))
        {
            return;
        }

        var scroll = RequirePage().ScrollState.Root;
        if (CurrentCaretLayout().GetPositionFromPoint(host, x + scroll.OffsetX, y + scroll.OffsetY) is { } point)
        {
            document.Editor.CollapseTo(host, point);
        }
    }

    private CaretGeometry CurrentCaretLayout()
    {
        RelayoutIfNeeded();
        return new CaretGeometry(RequirePage().Root);
    }
}
