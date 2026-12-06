// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Common.Text;
using Starling.Dom.Editing;
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>A user edit of editable text, named by its [Input Events] <c>inputType</c>.</summary>
internal enum TextEdit
{
    Unknown = 0,
    InsertText,
    InsertLineBreak,
    DeleteContentBackward,
    DeleteContentForward,
    InsertReplacementText,

    /// <summary>Deletes back to the start of a word.</summary>
    DeleteWordBackward,

    /// <summary>Deletes forward to the start of the next word, as on Windows and Linux.</summary>
    DeleteWordForward,

    /// <summary>Deletes forward to the end of a word, as on macOS. Its <c>inputType</c> is also
    /// <c>deleteWordForward</c>.</summary>
    DeleteWordForwardToEnd,

    /// <summary>Replaces the selection with pasted text.</summary>
    InsertFromPaste,

    /// <summary>Deletes the selection that a cut put on the clipboard.</summary>
    DeleteByCut,
}

/// <summary>User editing of text controls: insertion and deletion with <c>beforeinput</c> and <c>input</c>, caret
/// movement, and committing a changed value with <c>change</c>.</summary>
public static class HtmlTextEditing
{
    /// <summary>The one entry point for an edit of <paramref name="target"/>. A text control that is not
    /// disabled or read-only changes its value and fires <c>input</c>; a user edit first fires a cancelable
    /// <c>beforeinput</c>, and an <c>execCommand</c> edit does not, as browsers do. An edit that changes
    /// nothing, such as Backspace at the start, fires no <c>input</c>. Inserted text is cut to fit
    /// <c>maxlength</c> without splitting a surrogate pair. The edit joins the document's undo history.
    /// Other targets ignore the edit. <paramref name="dispatch"/> fires the input events, so that the host
    /// can run a microtask checkpoint after each.</summary>
    internal static void Edit(Element target, TextEdit edit, string text, EditOrigin origin, Action<EventTarget, Event> dispatch)
    {
        if (!HtmlFormControls.IsTextControl(target) || !IsEditable(target))
        {
            return;
        }

        if (edit == TextEdit.InsertFromPaste)
        {
            text = PastedText(target, text);
        }

        var data = edit is TextEdit.InsertText or TextEdit.InsertReplacementText or TextEdit.InsertFromPaste ? text : null;
        if (origin == EditOrigin.User)
        {
            var before = InputEvent("beforeinput", edit, data, target, cancelable: true);
            dispatch(target, before);
            if (before.DefaultPrevented || !IsEditable(target))
            {
                return;
            }
        }

        if (EditRange(target, edit, text) is not { } range)
        {
            return;
        }

        var previous = ControlState.Of(target);
        var value = previous.Value;
        HtmlFormControls.SetValueFromUser(target, string.Concat(value.AsSpan(0, range.Start), range.Text, value.AsSpan(range.End)));
        var caret = range.Start + range.Text.Length;
        HtmlFormControls.SetSelectionRange(target, caret, caret, "none");
        var input = InputEvent("input", edit, data is null ? null : range.Text, target, cancelable: false);
        target.OwnerDocument?.Editor.RecordControlEdit(target, previous, ControlState.Of(target), input.InputType);
        dispatch(target, input);
    }

    /// <summary>Replaces the whole value of a text control as autofill does, with <c>beforeinput</c> and
    /// <c>input</c> of type <c>insertReplacementText</c>, fired through <paramref name="dispatch"/>. A disabled or
    /// read-only control keeps its value.</summary>
    public static void ReplaceValueFromUser(Element control, string value, Action<EventTarget, Event> dispatch)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(dispatch);
        Edit(control, TextEdit.InsertReplacementText, value, EditOrigin.User, dispatch);
    }

    /// <summary>Fires <c>change</c> at <paramref name="control"/> when the user edited its value since the last
    /// commit and the value now differs from the committed one. Committing again without an edit fires
    /// nothing. <paramref name="dispatch"/> fires the event.</summary>
    public static void CommitChange(Element control, Action<EventTarget, Event> dispatch)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        if (control.FormStateIfAny is not { UncommittedEditBaseline: { } baseline } state)
        {
            return;
        }

        state.UncommittedEditBaseline = null;
        if (!string.Equals(baseline, HtmlFormControls.Value(control), StringComparison.Ordinal))
        {
            dispatch(control, HtmlActivation.ChangeEvent());
        }
    }

    /// <summary>The caret movements of a text control. Without <paramref name="extend"/> a selection collapses
    /// to its start for a backward move or its end for a forward move; otherwise the moving end of the
    /// selection moves while the other end stays. LineStart and LineEnd follow line breaks in the text.</summary>
    internal static void MoveCaret(Element control, CaretMove move, bool extend)
    {
        var value = HtmlFormControls.EditText(control);
        var start = Math.Clamp(control.SelectionStart, 0, value.Length);
        var end = Math.Clamp(control.SelectionEnd, start, value.Length);
        var backward = control.SelectionDirection == "backward";
        var anchor = backward ? end : start;
        var focus = backward ? start : end;
        if (!extend && start != end && move is CaretMove.Left or CaretMove.Right)
        {
            var collapsed = move is CaretMove.Left ? start : end;
            HtmlFormControls.SetSelectionRange(control, collapsed, collapsed, "none");
            return;
        }

        var moved = move switch
        {
            CaretMove.Left => PreviousBoundary(value, focus),
            CaretMove.Right => NextBoundary(value, focus),
            CaretMove.LineStart => focus == 0 ? 0 : value.LastIndexOf('\n', focus - 1) + 1,
            CaretMove.LineEnd => value.IndexOf('\n', focus) is var next and >= 0 ? next : value.Length,
            CaretMove.WordStartBackward => WordBoundaries.PreviousWordStart(value, focus),
            CaretMove.WordStartForward => WordBoundaries.NextWordStart(value, focus),
            CaretMove.WordEndForward => WordBoundaries.NextWordEnd(value, focus),
            _ => focus,
        };
        if (!extend)
        {
            HtmlFormControls.SetSelectionRange(control, moved, moved, "none");
            return;
        }

        var direction = moved == anchor ? "none" : moved < anchor ? "backward" : "forward";
        HtmlFormControls.SetSelectionRange(control, Math.Min(anchor, moved), Math.Max(anchor, moved), direction);
    }

    // The caret offset after a vertical move and the column it aims for, so that consecutive moves through
    // shorter lines return to that column: a character count between line breaks without layout, a pen
    // position across visual lines with it.
    private abstract record GoalColumn(int Offset)
    {
        public sealed record Characters(int Offset, int Column) : GoalColumn(Offset);

        public sealed record Pixels(int Offset, double X) : GoalColumn(Offset);
    }

    private static readonly ConditionalWeakTable<Element, GoalColumn> GoalColumns = [];

    /// <summary>ArrowUp, ArrowDown, PageUp and PageDown. A single-line input moves to the start or end. In a
    /// textarea with <paramref name="view"/>, ArrowUp and ArrowDown move to the nearest offset at the same pen
    /// position on the neighbouring visual line, and PageUp and PageDown move by the height of the content box;
    /// consecutive moves keep the pen position they started from. Without layout, ArrowUp and ArrowDown move by
    /// the same column between line breaks and PageUp and PageDown move to the start or end. From the first or
    /// last line a move goes to the start or end.</summary>
    internal static void MoveCaretVertically(Element control, bool forward, bool page, bool extend, TextControlView? view)
    {
        var value = HtmlFormControls.EditText(control);
        var start = Math.Clamp(control.SelectionStart, 0, value.Length);
        var end = Math.Clamp(control.SelectionEnd, start, value.Length);
        var backward = control.SelectionDirection == "backward";
        var anchor = backward ? end : start;
        var focus = backward ? start : end;
        var target = forward ? value.Length : 0;
        var affinity = CaretAffinity.Downstream;
        GoalColumn? goal = null;
        GoalColumns.TryGetValue(control, out var kept);
        if (control.LocalName == "textarea" && view is not null)
        {
            var lines = view.Lines;
            var focusAffinity = start == end ? HtmlFormControls.SelectionAffinity(control) : CaretAffinity.Downstream;
            var line = lines.LineIndexOf(focus, focusAffinity);
            var x = kept is GoalColumn.Pixels pixels && pixels.Offset == focus ? pixels.X : lines.Lines[line].XOf(focus);
            if (VisualLineMove(view, line, forward, page) is { } next)
            {
                target = lines.Lines[next].OffsetAt(x);
                affinity = lines.AffinityOn(next, target);
                goal = new GoalColumn.Pixels(target, x);
            }
        }
        else if (control.LocalName == "textarea" && !page)
        {
            var lineStart = focus == 0 ? 0 : value.LastIndexOf('\n', focus - 1) + 1;
            var column = kept is GoalColumn.Characters characters && characters.Offset == focus ? characters.Column : focus - lineStart;
            if (LogicalLineMove(value, focus, forward, column) is { } moved)
            {
                target = moved;
                goal = new GoalColumn.Characters(moved, column);
            }
        }

        SelectTo(control, anchor, target, extend, affinity);
        if (goal is not null)
        {
            GoalColumns.AddOrUpdate(control, goal);
        }
        else
        {
            GoalColumns.Remove(control);
        }
    }

    /// <summary>Home and End. In a textarea with <paramref name="view"/> they go to the start or end of the
    /// visual line; otherwise to the start or end of the text between line breaks.</summary>
    internal static void MoveCaretToLineEdge(Element control, bool end, bool extend, TextControlView? view)
    {
        if (control.LocalName != "textarea" || view is null)
        {
            MoveCaret(control, end ? CaretMove.LineEnd : CaretMove.LineStart, extend);
            return;
        }

        var value = HtmlFormControls.EditText(control);
        var start = Math.Clamp(control.SelectionStart, 0, value.Length);
        var selectionEnd = Math.Clamp(control.SelectionEnd, start, value.Length);
        var backward = control.SelectionDirection == "backward";
        var anchor = backward ? selectionEnd : start;
        var focus = backward ? start : selectionEnd;
        var lines = view.Lines;
        var index = lines.LineIndexOf(focus, start == selectionEnd ? HtmlFormControls.SelectionAffinity(control) : CaretAffinity.Downstream);
        var line = lines.Lines[index];
        var target = end ? line.End : line.Start;
        SelectTo(control, anchor, target, extend, lines.AffinityOn(index, target));
        GoalColumns.Remove(control);
    }

    // Moves the focus of the selection to target, or collapses the selection there.
    private static void SelectTo(Element control, int anchor, int target, bool extend, CaretAffinity affinity)
    {
        if (extend)
        {
            var direction = target == anchor ? "none" : target < anchor ? "backward" : "forward";
            HtmlFormControls.SetSelectionRange(control, Math.Min(anchor, target), Math.Max(anchor, target), direction);
        }
        else
        {
            HtmlFormControls.SetSelectionRange(control, target, target, "none");
        }

        if (target == anchor || !extend)
        {
            HtmlFormControls.SetSelectionAffinity(control, affinity);
        }
    }

    // The visual line a vertical move lands on, or null when it leaves the first or last line.
    private static int? VisualLineMove(TextControlView view, int line, bool forward, bool page)
    {
        var lines = view.Lines;
        var last = lines.Lines.Count - 1;
        if (forward ? line == last : line == 0)
        {
            return null;
        }

        if (!page)
        {
            return forward ? line + 1 : line - 1;
        }

        var current = lines.Lines[line];
        var distance = Math.Max(view.VisibleHeight, current.Height);
        var next = lines.LineIndexAt(current.Top + (current.Height / 2) + (forward ? distance : -distance));
        return forward ? Math.Max(next, line + 1) : Math.Min(next, line - 1);
    }

    // The column on the neighbouring line between line breaks, clamped to its length, or null on the first or
    // last line.
    private static int? LogicalLineMove(string value, int focus, bool forward, int column)
    {
        var lineStart = focus == 0 ? 0 : value.LastIndexOf('\n', focus - 1) + 1;
        if (forward)
        {
            var lineEnd = value.IndexOf('\n', focus);
            if (lineEnd < 0)
            {
                return null;
            }

            var nextEnd = value.IndexOf('\n', lineEnd + 1);
            return Math.Min(lineEnd + 1 + column, nextEnd < 0 ? value.Length : nextEnd);
        }

        if (lineStart == 0)
        {
            return null;
        }

        var previousStart = lineStart == 1 ? 0 : value.LastIndexOf('\n', lineStart - 2) + 1;
        return Math.Min(previousStart + column, lineStart - 1);
    }

    /// <summary>True when the user may change the control's value: it is neither disabled nor read-only.</summary>
    internal static bool IsEditable(Element control)
        => !HtmlFormControls.IsActuallyDisabled(control)
            && !(control.HasAttribute("readonly")
                && (control.LocalName == "textarea" || HtmlInputTypes.SupportsReadOnly(HtmlFormControls.InputType(control))));

    private readonly record struct EditSpan(int Start, int End, string Text);

    // The span the edit replaces and its replacement, or null when the edit would change nothing.
    private static EditSpan? EditRange(Element control, TextEdit edit, string text)
    {
        var value = HtmlFormControls.EditText(control);
        var start = Math.Clamp(control.SelectionStart, 0, value.Length);
        var end = Math.Clamp(control.SelectionEnd, start, value.Length);
        switch (edit)
        {
            case TextEdit.DeleteContentBackward when start == end:
                start = PreviousBoundary(value, start);
                break;
            case TextEdit.DeleteContentForward when start == end:
                end = NextBoundary(value, end);
                break;
            case TextEdit.DeleteWordBackward when start == end:
                start = WordBoundaries.PreviousWordStart(value, start);
                break;
            case TextEdit.DeleteWordForward when start == end:
                end = WordBoundaries.NextWordStart(value, end);
                break;
            case TextEdit.DeleteWordForwardToEnd when start == end:
                end = WordBoundaries.NextWordEnd(value, end);
                break;
            case TextEdit.InsertText or TextEdit.InsertLineBreak or TextEdit.InsertFromPaste:
                text = FitMaxLength(control, value.Length - (end - start), text);
                break;
            case TextEdit.InsertReplacementText:
                text = FitMaxLength(control, 0, text);
                return text == value ? null : new EditSpan(0, value.Length, text);
        }

        return start == end && text.Length == 0 ? null : new EditSpan(start, end, text);
    }

    // A textarea keeps pasted line breaks as line feeds. A single-line control replaces each with a space, as
    // Chrome and Firefox do.
    private static string PastedText(Element control, string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return control.LocalName == "textarea" ? normalized : normalized.Replace('\n', ' ');
    }

    // [HTML] maxlength applies to textarea and the input types with a length; the user may not exceed it.
    private static string FitMaxLength(Element control, int keptLength, string text)
    {
        var applies = control.LocalName == "textarea" || HtmlInputTypes.SupportsLength(HtmlFormControls.InputType(control));
        var max = applies ? ReflectedAttributes.GetNonNegativeLong(control, "maxlength", -1) : -1;
        if (max < 0 || keptLength + text.Length <= max)
        {
            return text;
        }

        var room = (int)Math.Max(0, max - keptLength);
        if (room > 0 && char.IsHighSurrogate(text[room - 1]))
        {
            room--;
        }

        return text[..room];
    }

    // Caret moves and character deletion step over whole extended grapheme clusters [UAX #29].
    private static int PreviousBoundary(string value, int offset)
        => offset <= 0 ? 0 : GraphemeBreaks.Preceding(value, Math.Min(offset, value.Length));

    private static int NextBoundary(string value, int offset)
        => offset >= value.Length ? value.Length : GraphemeBreaks.Following(value, Math.Max(offset, 0));

    private static InputEvent InputEvent(string type, TextEdit edit, string? data, Element target, bool cancelable)
        => new(type, new EventInit(Bubbles: true, Cancelable: cancelable, Composed: true))
        {
            Data = data,
            InputType = edit switch
            {
                TextEdit.InsertText => "insertText",
                TextEdit.InsertLineBreak => "insertLineBreak",
                TextEdit.DeleteContentBackward => "deleteContentBackward",
                TextEdit.DeleteContentForward => "deleteContentForward",
                TextEdit.InsertReplacementText => "insertReplacementText",
                TextEdit.DeleteWordBackward => "deleteWordBackward",
                TextEdit.DeleteWordForward or TextEdit.DeleteWordForwardToEnd => "deleteWordForward",
                TextEdit.InsertFromPaste => "insertFromPaste",
                TextEdit.DeleteByCut => "deleteByCut",
                _ => throw new ArgumentOutOfRangeException(nameof(edit), edit, "Unknown edit."),
            },
            View = target.OwnerDocument?.WindowTarget,
            IsTrusted = true,
        };
}

/// <summary>A caret movement key in a text control.</summary>
internal enum CaretMove
{
    Unknown = 0,
    Left,
    Right,
    LineStart,
    LineEnd,
    WordStartBackward,
    WordStartForward,
    WordEndForward,
}
