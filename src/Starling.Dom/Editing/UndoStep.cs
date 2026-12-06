// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Editing;

/// <summary>One step of a document's undo history: an edit of an editing host or of a text
/// control's value.</summary>
internal abstract record UndoStep
{
    /// <summary>DOM changes in an editing host.</summary>
    public sealed record Host(EditTransaction Transaction) : UndoStep;

    /// <summary>A change of a text control's value and selection.</summary>
    public sealed record Control(Element Element, ControlState Before, ControlState After, string InputType) : UndoStep;
}

/// <summary>A text control's value with its selection offsets.</summary>
internal readonly record struct ControlState(string Value, int Start, int End)
{
    public static ControlState Of(Element control)
        => new(HtmlFormControls.EditText(control), control.SelectionStart, control.SelectionEnd);

    public void Restore(Element control)
    {
        HtmlFormControls.SetValueFromUser(control, Value);
        HtmlFormControls.SetSelectionRange(control, Start, End, "none");
    }
}
