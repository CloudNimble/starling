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
    /// nothing.</summary>
    public static void CommitChange(Element control)
    {
        if (control.FormStateIfAny is not { UncommittedEditBaseline: { } baseline } state)
        {
            return;
        }

        state.UncommittedEditBaseline = null;
        if (!string.Equals(baseline, HtmlFormControls.Value(control), StringComparison.Ordinal))
        {
            HtmlActivation.FireChange(control);
        }
    }

    /// <summary>The caret movements of a text control. Without <paramref name="extend"/> a selection collapses
    /// to its start for a backward move or its end for a forward move; otherwise the moving end of the
    /// selection moves while the other end stays. Home and End follow line breaks in the text, not wrapped lines.</summary>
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
    // shorter lines return to that column.
    private sealed record GoalColumn(int Offset, int Column);

    private static readonly ConditionalWeakTable<Element, GoalColumn> GoalColumns = [];

    /// <summary>ArrowUp, ArrowDown, PageUp and PageDown. A single-line input moves to the start or end. In a
    /// textarea, ArrowUp and ArrowDown move to the same column of the neighbouring line between line breaks, and
    /// keep the column they started from across consecutive moves; from the first or last line they move to the
    /// start or end. PageUp and PageDown move to the start or end, since layout gives a textarea one line.</summary>
    internal static void MoveCaretVertically(Element control, bool forward, bool page, bool extend)
    {
        var value = HtmlFormControls.EditText(control);
        var start = Math.Clamp(control.SelectionStart, 0, value.Length);
        var end = Math.Clamp(control.SelectionEnd, start, value.Length);
        var backward = control.SelectionDirection == "backward";
        var anchor = backward ? end : start;
        var focus = backward ? start : end;
        var target = forward ? value.Length : 0;
        GoalColumn? goal = null;
        if (control.LocalName == "textarea" && !page)
        {
            var lineStart = focus == 0 ? 0 : value.LastIndexOf('\n', focus - 1) + 1;
            var column = GoalColumns.TryGetValue(control, out var kept) && kept.Offset == focus ? kept.Column : focus - lineStart;
            if (LogicalLineMove(value, focus, forward, column) is { } moved)
            {
                target = moved;
                goal = new GoalColumn(moved, column);
            }
        }

        if (extend)
        {
            var direction = target == anchor ? "none" : target < anchor ? "backward" : "forward";
            HtmlFormControls.SetSelectionRange(control, Math.Min(anchor, target), Math.Max(anchor, target), direction);
        }
        else
        {
            HtmlFormControls.SetSelectionRange(control, target, target, "none");
        }

        if (goal is not null)
        {
            GoalColumns.AddOrUpdate(control, goal);
        }
        else
        {
            GoalColumns.Remove(control);
        }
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
