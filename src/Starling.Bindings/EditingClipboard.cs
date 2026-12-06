// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Common.Encoding;
using Starling.Dom;
using Starling.Dom.Editing;
using Starling.Dom.Events;
using Starling.Html;
using Starling.Js.Hosting;
using Starling.Net;

namespace Starling.Bindings;

/// <summary>A clipboard action that the user or <c>execCommand</c> runs.</summary>
public enum ClipboardAction
{
    Copy = 1,
    Cut = 2,
    Paste = 3,
}

/// <summary>
/// Clipboard API §8 clipboard actions on a document, over the session's clipboard store. Each fires a
/// trusted, cancelable <c>copy</c>, <c>cut</c> or <c>paste</c> <see cref="ClipboardEvent"/>. An uncancelled
/// copy or cut writes the selection as <c>text/plain</c> and <c>text/html</c>, and a cut then deletes it
/// from an editable context. A cancelled copy or cut writes what listeners put in <c>clipboardData</c>.
/// An uncancelled paste inserts the clipboard into the focused text control or editing host: sanitized
/// HTML into an editing host, plain text into a <c>plaintext-only</c> host or a text control.
/// </summary>
public static class EditingClipboard
{
    private const string PlainText = "text/plain";
    private const string Html = "text/html";

    /// <summary>Runs <paramref name="action"/>. A cut or paste from <see cref="EditOrigin.User"/> fires a
    /// cancelable <c>beforeinput</c> before it edits. <paramref name="dispatch"/> fires every event, so that
    /// the host can run a microtask checkpoint after each.</summary>
    public static void Run(Document document, ClipboardAction action, SessionClipboard store, EditOrigin origin,
        Action<EventTarget, Event> dispatch)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(dispatch);
        var data = action == ClipboardAction.Paste ? DataTransfer.ReadOnly(Read(store)) : new DataTransfer();
        var type = action switch
        {
            ClipboardAction.Copy => "copy",
            ClipboardAction.Cut => "cut",
            _ => "paste",
        };
        var clipboardEvent = new ClipboardEvent(type, new EventInit(Bubbles: true, Cancelable: true, Composed: true))
        {
            ClipboardData = data,
            IsTrusted = true,
        };
        dispatch(Target(document), clipboardEvent);
        var items = data.TextItems();
        data.Disable();
        if (action == ClipboardAction.Paste)
        {
            if (!clipboardEvent.DefaultPrevented)
            {
                Paste(document, items, origin, dispatch);
            }

            return;
        }

        if (clipboardEvent.DefaultPrevented)
        {
            if (items.Count > 0)
            {
                Write(store, items);
            }

            return;
        }

        if (Selected(document) is not { } selected)
        {
            return;
        }

        Write(store, selected);
        if (action == ClipboardAction.Cut)
        {
            DeleteSelection(document, origin, dispatch);
        }
    }

    // [Clipboard API] §8.3 the focused text control or editing host, else the element where the selection
    // starts, else the body.
    private static EventTarget Target(Document document)
    {
        if (document.FocusedElement is { } focused && (HtmlFormControls.IsTextControl(focused) || EditingHost.Of(focused) is not null))
        {
            return focused;
        }

        if (document.Selection.Range is { } range)
        {
            return range.StartContainer as Element ?? range.StartContainer.ParentElement ?? (EventTarget)range.StartContainer;
        }

        return document.Body ?? document.DocumentElement ?? (EventTarget)document;
    }

    // The selected text and markup, or null when nothing is selected. A password field gives nothing.
    private static IReadOnlyList<(string Format, string Data)>? Selected(Document document)
    {
        if (FocusedTextControl(document) is { } control)
        {
            var value = HtmlFormControls.EditText(control);
            var start = Math.Clamp(control.SelectionStart, 0, value.Length);
            var end = Math.Clamp(control.SelectionEnd, start, value.Length);
            return start == end || HtmlFormControls.InputType(control) == "password" ? null : [(PlainText, value[start..end])];
        }

        if (document.Selection.Range is not { Collapsed: false } range)
        {
            return null;
        }

        return [(PlainText, RenderedText.Get(WindowBinding.LayoutHostForDocument(document), range)),
            (Html, HtmlSerializer.SerializeChildren(range.CloneContents()))];
    }

    private static void DeleteSelection(Document document, EditOrigin origin, Action<EventTarget, Event> dispatch)
    {
        if (FocusedTextControl(document) is { } control)
        {
            HtmlTextEditing.Edit(control, TextEdit.DeleteByCut, string.Empty, origin, dispatch);
        }
        else if (SelectionHost(document) is { } host)
        {
            document.Editor.Perform(host, new EditAction.Cut(), origin, dispatch);
        }
    }

    private static void Paste(Document document, IReadOnlyList<(string Format, string Data)> items, EditOrigin origin,
        Action<EventTarget, Event> dispatch)
    {
        var text = Find(items, PlainText);
        if (FocusedTextControl(document) is { } control)
        {
            if (!string.IsNullOrEmpty(text))
            {
                HtmlTextEditing.Edit(control, TextEdit.InsertFromPaste, text, origin, dispatch);
            }

            return;
        }

        if (SelectionHost(document) is not { } host)
        {
            return;
        }

        // [Input Events] the input events of the paste carry what it inserts, read-only.
        EditAction? action;
        if (EditingHost.IsPlaintextOnly(host))
        {
            action = string.IsNullOrEmpty(text) ? null : new EditAction.PasteText(text, DataTransfer.ReadOnly([(PlainText, text)]));
        }
        else if (Find(items, Html) is { Length: > 0 } markup)
        {
            var fragment = HtmlDomBindings.ParseEditingFragment(host, markup);
            PasteSanitizer.Sanitize(fragment);
            action = new EditAction.PasteFragment(fragment, DataTransfer.ReadOnly(items));
        }
        else
        {
            action = string.IsNullOrEmpty(text) ? null : TextFragment(document, text, DataTransfer.ReadOnly(items));
        }

        if (action is not null)
        {
            document.Editor.Perform(host, action, origin, dispatch);
        }
    }

    // Plain text in a rich editing host: each line break becomes a br element.
    private static EditAction TextFragment(Document document, string text, DataTransfer transfer)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        if (lines.Length == 1)
        {
            return new EditAction.PasteText(text, transfer);
        }

        var fragment = document.CreateDocumentFragment();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                fragment.AppendChild(document.CreateElement("br"));
            }

            if (lines[i].Length > 0)
            {
                fragment.AppendChild(document.CreateTextNode(lines[i]));
            }
        }

        return new EditAction.PasteFragment(fragment, transfer);
    }

    private static Element? FocusedTextControl(Document document)
        => document.FocusedElement is { } focused && HtmlFormControls.IsTextControl(focused) ? focused : null;

    private static Element? SelectionHost(Document document)
    {
        if (document.Selection.Range is not { } range || EditingHost.Of(range.StartContainer) is not { } host)
        {
            return null;
        }

        return ReferenceEquals(host, EditingHost.Of(range.EndContainer)) ? host : null;
    }

    private static string? Find(IReadOnlyList<(string Format, string Data)> items, string format)
    {
        foreach (var (itemFormat, data) in items)
        {
            if (itemFormat == format)
            {
                return data;
            }
        }

        return null;
    }

    // The text representations of the clipboard's first item.
    private static IEnumerable<(string Format, string Data)> Read(SessionClipboard store)
    {
        if (store.Items is not [var first, ..])
        {
            yield break;
        }

        foreach (var representation in first.Representations)
        {
            var format = representation.Format;
            if (!format.IsCustom && format.MimeType.Essence.StartsWith("text/", StringComparison.Ordinal))
            {
                yield return (format.MimeType.Essence, WhatwgDecoder.Utf8Decode(representation.Data.Bytes.Span));
            }
        }
    }

    private static void Write(SessionClipboard store, IReadOnlyList<(string Format, string Data)> items)
    {
        var representations = new List<ClipboardRepresentation>();
        foreach (var (format, data) in items)
        {
            if (ClipboardFormat.Parse(format) is { IsWritable: true } parsed)
            {
                representations.Add(new ClipboardRepresentation(parsed, new WebBlob(Encoding.UTF8.GetBytes(data), parsed.MimeType.Essence + ";charset=utf-8")));
            }
        }

        store.Write([new ClipboardEntry(representations, PresentationStyle.Unspecified)]);
    }
}
