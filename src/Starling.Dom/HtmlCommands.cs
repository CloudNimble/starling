// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Dom;

/// <summary>HTML §6.12.2 command buttons: a button with <c>commandfor</c>
/// fires a <c>command</c> event at its target, then runs the built-in
/// popover or dialog command.</summary>
public static class HtmlCommands
{
    private static readonly string[] BuiltIn =
        ["toggle-popover", "show-popover", "hide-popover", "close", "request-close", "show-modal"];

    /// <summary>The <c>command</c> IDL attribute: the built-in keyword, the
    /// custom command as written, or the empty string for an unknown value.</summary>
    public static string Command(Element button)
    {
        ArgumentNullException.ThrowIfNull(button);
        var value = button.GetAttribute("command") ?? "";
        if (value.StartsWith("--", StringComparison.Ordinal))
        {
            return value;
        }

        return BuiltIn.FirstOrDefault(k => k.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? "";
    }

    /// <summary>Runs the command of a button with a commandfor target.
    /// Returns false when the button has no target, so the popover target
    /// behavior applies instead.</summary>
    internal static bool Activate(Element button)
    {
        if (button.LocalName != "button" || HtmlFormControls.IsActuallyDisabled(button)
            || (HtmlFormControls.FormOwner(button) is not null && HtmlFormControls.IsSubmitButton(button))
            || ReflectedAttributes.GetElement(button, "commandfor") is not { } target)
        {
            return false;
        }

        var command = Command(button);
        if (command.Length == 0)
        {
            return true;
        }

        var custom = command.StartsWith("--", StringComparison.Ordinal);
        var isPopover = HtmlPopover.State(target) != PopoverState.None;
        var popoverCommand = command is "toggle-popover" or "show-popover" or "hide-popover";
        if (!custom && !isPopover && (popoverCommand || !IsDialog(target)))
        {
            return true;
        }

        var @event = new CommandEvent("command", new EventInit(Cancelable: true))
        {
            Source = button,
            Command = command,
            IsTrusted = true,
        };
        if (!target.DispatchEvent(@event) || !target.IsConnectedToDocument || custom)
        {
            return true;
        }

        if (isPopover && popoverCommand)
        {
            HtmlPopover.RunCommand(target, command, button);
        }
        else if (IsDialog(target))
        {
            RunDialogCommand(target, command, button);
        }

        return true;
    }

    private static void RunDialogCommand(Element dialog, string command, Element button)
    {
        var open = dialog.HasAttribute("open");
        var value = button.GetAttribute("value");
        switch (command)
        {
            case "close" when open:
                HtmlDialog.Close(dialog, value);
                break;
            case "request-close" when open:
                HtmlDialog.RequestClose(dialog, value);
                break;
            case "show-modal" when !open && !HtmlPopover.IsOpen(dialog):
                HtmlDialog.ShowModal(dialog);
                break;
        }
    }

    private static bool IsDialog(Element element) =>
        element.LocalName == "dialog" && element.Namespace == Element.HtmlNamespace;
}
