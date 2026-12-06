// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>What a key press does in an editing host. Hosts have no platform, so both the
/// Windows and Linux modifiers and the macOS ones work: Control or Alt with an arrow,
/// Backspace or Delete acts on words, Control or Meta with A, Z, Y, B, I or U runs the command,
/// and Meta with an arrow, or Control with Home or End, goes to a line or document edge.</summary>
public abstract record EditingKey
{
    private EditingKey()
    {
    }

    /// <summary>Runs an editing operation.</summary>
    public sealed record Edit(EditAction Action) : EditingKey;

    /// <summary>Moves the caret, or extends the selection when Shift is held.</summary>
    public sealed record Move(bool Extend, EditDirection Direction, CaretGranularity Granularity) : EditingKey;

    /// <summary>Selects the whole editing host.</summary>
    public sealed record SelectAll : EditingKey;

    /// <summary>The meaning of a key with modifiers, or null for a key editing ignores, such
    /// as Tab, Escape or a shortcut it does not know.</summary>
    public static EditingKey? Interpret(string key, bool shift, bool ctrl, bool alt, bool meta)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var command = ctrl || meta;
        var wordModifier = ctrl || alt;
        switch (key)
        {
            case "ArrowLeft" or "ArrowRight":
                {
                    var direction = key == "ArrowRight" ? EditDirection.Forward : EditDirection.Backward;
                    var granularity = meta ? CaretGranularity.LineBoundary : wordModifier ? CaretGranularity.Word : CaretGranularity.Character;
                    return new Move(shift, direction, granularity);
                }
            case "ArrowUp" or "ArrowDown":
                {
                    var direction = key == "ArrowDown" ? EditDirection.Forward : EditDirection.Backward;
                    return new Move(shift, direction, meta ? CaretGranularity.DocumentBoundary : CaretGranularity.Line);
                }
            case "Home" or "End":
                {
                    var direction = key == "End" ? EditDirection.Forward : EditDirection.Backward;
                    return new Move(shift, direction, ctrl ? CaretGranularity.DocumentBoundary : CaretGranularity.LineBoundary);
                }
            case "Backspace" or "Delete":
                {
                    var direction = key == "Delete" ? EditDirection.Forward : EditDirection.Backward;
                    return new Edit(new EditAction.Delete(direction, wordModifier ? DeletionUnit.Word : DeletionUnit.Character));
                }
            case "Enter":
                return command || alt ? null : new Edit(shift ? new EditAction.InsertLineBreak() : new EditAction.InsertParagraph());
        }

        // Alt with a character is an access key or menu shortcut. A host that composes
        // Option characters on macOS sends the composed character without Alt.
        if (!IsCharacter(key) || (alt && !command))
        {
            return null;
        }

        if (command)
        {
            return char.ToLowerInvariant(key[0]) switch
            {
                'a' when !shift => new SelectAll(),
                'z' => new Edit(shift ? new EditAction.Redo() : new EditAction.Undo()),
                'y' when ctrl && !shift => new Edit(new EditAction.Redo()),
                'b' when !shift => new Edit(new EditAction.ToggleFormat(InlineFormat.Bold)),
                'i' when !shift => new Edit(new EditAction.ToggleFormat(InlineFormat.Italic)),
                'u' when !shift => new Edit(new EditAction.ToggleFormat(InlineFormat.Underline)),
                _ => null,
            };
        }

        return new Edit(new EditAction.InsertText(key));
    }

    private static bool IsCharacter(string key) => key.Length == 1 || (key.Length == 2 && char.IsSurrogatePair(key, 0));
}
