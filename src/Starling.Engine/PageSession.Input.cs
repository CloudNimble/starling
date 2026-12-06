// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings;
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Js.Hosting;
using Starling.Dom.Events;
using Starling.Layout.Box;

namespace Starling.Engine;

public sealed partial class PageSession
{
    private (LaidOutPage Page, Element Element, bool Rendered)? _focusRendered;

    public Task<PageState> FocusAsync(string selector, CancellationToken ct = default)
        => StateAsync(() =>
        {
            HtmlFocus.FocusFromUser(First(selector), FocusTrigger.Keyboard);
            RelayoutIfNeeded();
            return State();
        }, ct);

    /// <summary>
    /// Types <paramref name="text"/> one character at a time, a surrogate pair counting as one. Each character is
    /// a <see cref="PressKeyAsync"/>, with Shift held where a US keyboard needs it. Empty text fires nothing.
    /// </summary>
    /// <exception cref="NoTextControlFocusedException">
    /// A character found no focused text control or editing host taking input, or the text is empty and none has focus. The key events of
    /// every character have fired by then.
    /// </exception>
    public Task<PageState> TypeTextAsync(string text, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(text);
            var document = RequirePage().Document;
            var missing = text.Length == 0 ? NoTextControl(document, document.FocusedElement) : null;
            for (var index = 0; index < text.Length;)
            {
                var length = char.IsSurrogatePair(text, index) ? 2 : 1;
                var character = text.Substring(index, length);
                index += length;
                var shift = KeyboardKeys.Physical(character).Shifted ? EventModifiers.Shift : EventModifiers.None;
                var receiver = PressKey(document, character, shift);
                missing ??= NoTextControl(document, receiver);
            }
            // Key handlers may have changed the page, so lay out before reporting the failure.
            RelayoutIfNeeded();
            return missing is null ? State() : throw missing;
        }, ct);

    /// <summary>
    /// Presses and releases <paramref name="key"/>, a UI Events <c>key</c> value such as <c>a</c>, <c>Enter</c> or
    /// <c>ArrowLeft</c>, with the given modifiers held. <c>keydown</c> and <c>keyup</c> target the focused element,
    /// or the body when none has focus. They carry the <c>code</c>, <c>keyCode</c> and <c>location</c> of the US
    /// keyboard key. Unless the page cancels them, the key runs the browser default actions that
    /// <see cref="HtmlKeyboard"/> lists. Control or Meta with C, X or V copies, cuts or pastes through
    /// <see cref="Clipboard"/>.
    /// </summary>
    public Task<PageState> PressKeyAsync(string key, bool shift = false, bool ctrl = false,
        bool alt = false, bool meta = false, CancellationToken ct = default)
        => StateAsync(() =>
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            var modifiers = (shift ? EventModifiers.Shift : 0) | (ctrl ? EventModifiers.Control : 0)
                | (alt ? EventModifiers.Alt : 0) | (meta ? EventModifiers.Meta : 0);
            _ = PressKey(RequirePage().Document, key, modifiers);
            RelayoutIfNeeded();
            return State();
        }, ct);

    // keydown and keyup go through the page's scripting so keydown grants user activation. Each targets the
    // element focused when it fires, since keydown listeners and defaults can move focus. Returns the element
    // focused after keydown's listeners, which receives a typed character.
    private Element? PressKey(Document document, string key, EventModifiers modifiers)
    {
        var down = KeyboardKeys.Create("keydown", key, modifiers, document.WindowTarget);
        var downTarget = HtmlKeyboard.KeyTarget(document);
        Dispatch(downTarget, down);
        var receiver = document.FocusedElement;
        var caret = TextControlCaretState(document);
        if (!down.DefaultPrevented && ClipboardShortcut(down) is { } clipboard)
        {
            EditingClipboard.Run(document, clipboard, _engine.Clipboard, EditOrigin.User, Dispatch);
        }
        else
        {
            HtmlKeyboard.KeyDown(document, downTarget, down, CurrentCaretLayout, Dispatch);
        }

        RevealTextControlCaretAfter(caret);
        var up = KeyboardKeys.Create("keyup", key, modifiers, document.WindowTarget);
        var upTarget = HtmlKeyboard.KeyTarget(document);
        Dispatch(upTarget, up);
        HtmlKeyboard.KeyUp(document, upTarget, up);
        return receiver;
    }

    /// <summary>The session's clipboard, which copy, cut, paste and <c>navigator.clipboard</c> use. It lives in
    /// memory and is never the operating system clipboard. A host may seed or read it.</summary>
    public SessionClipboard Clipboard => _engine.Clipboard;

    // Control or Meta with C, X or V copies, cuts or pastes.
    private static ClipboardAction? ClipboardShortcut(KeyboardEvent keydown)
    {
        if (!(keydown.CtrlKey || keydown.MetaKey) || keydown.AltKey || keydown.ShiftKey)
        {
            return null;
        }

        return keydown.Key switch
        {
            "c" or "C" => ClipboardAction.Copy,
            "x" or "X" => ClipboardAction.Cut,
            "v" or "V" => ClipboardAction.Paste,
            _ => null,
        };
    }

    private static NoTextControlFocusedException? NoTextControl(Document document, Element? focused) => focused switch
    {
        _ when Starling.Dom.Editing.EditingHost.ForInput(document) is not null => null,
        null => new NoTextControlFocusedException("No element is focused."),
        _ when HtmlFormControls.IsTextControl(focused) => null,
        _ => new NoTextControlFocusedException("The focused element is not a text control."),
    };

    // [HTML] "update the rendering": a focused element that is no longer focusable or rendered loses focus.
    private void FixUpFocus()
    {
        var page = RequirePage();
        if (page.Document.FocusedElement is not { } focused)
        {
            return;
        }

        // Only a relayout, which replaces the page, can change whether the element has a box.
        if (_focusRendered is not { } known || !ReferenceEquals(known.Page, page) || !ReferenceEquals(known.Element, focused))
        {
            _focusRendered = known = (page, focused, HasBox(page.Root, focused));
        }

        HtmlFocus.FixUp(page.Document, known.Rendered);

        static bool HasBox(Box box, Element element)
        {
            if (ReferenceEquals(box.Element, element))
            {
                return true;
            }

            foreach (var child in box.Children)
            {
                if (HasBox(child, element))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void Dispatch(EventTarget target, Event evt)
    {
        evt.IsTrusted = true;
        if (RequirePage().Scripting is { } scripting)
        {
            scripting.DispatchEvent(target, evt);
        }
        else
        {
            target.DispatchEvent(evt);
        }
    }

    private static void ValidatePoint(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Coordinates must be finite.");
        }
    }
}
