// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Dom.Editing;

/// <summary>An editing operation on the selection of an editing host. Each case names its
/// Input Events <c>inputType</c>.</summary>
public abstract record EditAction
{
    private EditAction()
    {
    }

    /// <summary>The Input Events §5.1 <c>inputType</c> of the operation.</summary>
    public abstract string InputType { get; }

    /// <summary>The <c>data</c> of the operation's input events, or null.</summary>
    public virtual string? Data => null;

    /// <summary>The <c>dataTransfer</c> of the operation's input events, or null.</summary>
    public virtual DataTransferStore? Transfer => null;

    /// <summary>Replaces the selection with text.</summary>
    public sealed record InsertText(string Text) : EditAction
    {
        public override string InputType => "insertText";

        public override string? Data => Text;
    }

    /// <summary>Splits the block at the selection, or inserts a line feed in a plaintext-only host.</summary>
    public sealed record InsertParagraph : EditAction
    {
        public override string InputType => "insertParagraph";
    }

    /// <summary>Inserts a <c>br</c>, or a line feed in a plaintext-only host.</summary>
    public sealed record InsertLineBreak : EditAction
    {
        public override string InputType => "insertLineBreak";
    }

    /// <summary>Deletes the selection, or one unit next to a collapsed selection.</summary>
    public sealed record Delete(EditDirection Direction, DeletionUnit Unit) : EditAction
    {
        public override string InputType => (Direction, Unit) switch
        {
            (EditDirection.Backward, DeletionUnit.Character) => "deleteContentBackward",
            (EditDirection.Forward, DeletionUnit.Character) => "deleteContentForward",
            (EditDirection.Backward, DeletionUnit.Word) => "deleteWordBackward",
            _ => "deleteWordForward",
        };
    }

    /// <summary>Replaces the selection with parsed markup, as <c>execCommand("insertHTML")</c> does.</summary>
    public sealed record InsertFragment(DocumentFragment Fragment) : EditAction
    {
        public override string InputType => "insertHTML";
    }

    /// <summary>Replaces the selection with pasted text. Its input events have null <c>data</c> and carry
    /// the pasted content in <paramref name="Pasted"/>, as Input Events specifies for an editing host.</summary>
    public sealed record PasteText(string Text, DataTransferStore Pasted) : EditAction
    {
        public override string InputType => "insertFromPaste";

        public override DataTransferStore? Transfer => Pasted;
    }

    /// <summary>Replaces the selection with pasted markup, already sanitized. Its input events carry the
    /// pasted content in <paramref name="Pasted"/>.</summary>
    public sealed record PasteFragment(DocumentFragment Fragment, DataTransferStore Pasted) : EditAction
    {
        public override string InputType => "insertFromPaste";

        public override DataTransferStore? Transfer => Pasted;
    }

    /// <summary>Deletes the selection that a cut put on the clipboard.</summary>
    public sealed record Cut : EditAction
    {
        public override string InputType => "deleteByCut";
    }

    /// <summary>Applies an inline format to the selection, or removes it when the whole selection
    /// already has it. A collapsed selection sets the format of the next inserted text.</summary>
    public sealed record ToggleFormat(InlineFormat Format) : EditAction
    {
        public override string InputType => Format switch
        {
            InlineFormat.Bold => "formatBold",
            InlineFormat.Italic => "formatItalic",
            _ => "formatUnderline",
        };
    }

    /// <summary>Reverts the last operation in the undo history.</summary>
    public sealed record Undo : EditAction
    {
        public override string InputType => "historyUndo";
    }

    /// <summary>Applies the last undone operation again.</summary>
    public sealed record Redo : EditAction
    {
        public override string InputType => "historyRedo";
    }
}

/// <summary>A direction in document order.</summary>
public enum EditDirection
{
    Forward = 1,
    Backward = 2,
}

/// <summary>What a deletion next to a collapsed selection removes.</summary>
public enum DeletionUnit
{
    Character = 1,
    Word = 2,
}

/// <summary>An inline format that <c>execCommand</c> toggles.</summary>
public enum InlineFormat
{
    Bold = 1,
    Italic = 2,
    Underline = 3,
}

/// <summary>Selection API §3 <c>modify()</c> granularities that Starling implements.</summary>
public enum CaretGranularity
{
    Character = 1,
    Word = 2,
    Line = 3,
    LineBoundary = 4,
    Paragraph = 5,
    ParagraphBoundary = 6,
    DocumentBoundary = 7,
    Sentence = 8,
    SentenceBoundary = 9,
}

/// <summary>Who asked for an edit. Input from the user fires a cancelable <c>beforeinput</c>
/// first. Script commands fire only <c>input</c>.</summary>
public enum EditOrigin
{
    User = 1,
    Script = 2,
}
