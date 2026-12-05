// SPDX-License-Identifier: Apache-2.0
using System.Globalization;

namespace Starling.Headless.Browse.Terminal;

internal readonly record struct BrowseTransition(BrowseState State, BrowseEffect? Effect);

internal static class BrowseReducer
{
    public static BrowseTransition Reduce(BrowseState state, BrowseKey key, int viewportHeight) =>
        state.Mode switch
        {
            BrowseMode.Browsing => Browse(state, key, Math.Max(1, viewportHeight)),
            BrowseMode.EditingField edit => EditText(
                state,
                key,
                edit.Buffer,
                buffer => new BrowseMode.EditingField(edit.Row, buffer),
                buffer => new BrowseEffect.SetText(edit.Row, buffer)),
            BrowseMode.EnteringUrl url => EditText(
                state,
                key,
                url.Buffer,
                static buffer => new BrowseMode.EnteringUrl(buffer),
                static buffer => string.IsNullOrWhiteSpace(buffer) ? null : new BrowseEffect.OpenUrl(buffer.Trim())),
            _ => throw new InvalidOperationException($"Unknown mode {state.Mode}."),
        };

    /// <summary>Mouse reports act only on a picture shown while browsing.</summary>
    public static BrowseTransition ReducePointer(BrowseState state, PointerInput pointer, PlacedPicture? picture)
    {
        if (state.Mode is not BrowseMode.Browsing || state.View != BrowseView.Picture || picture is null)
        {
            return Next(state);
        }

        ViewportPoint? At(ScreenCell cell) =>
            picture.Box.PointAt(cell, picture.Picture.Width, picture.Picture.Height) is { } point
                ? picture.Picture.ToViewport(point)
                : null;
        return pointer switch
        {
            PointerInput.Wheel wheel => Scroll(state, new PictureScroll.Lines(wheel.Lines)),
            PointerInput.Click click when At(click.Cell) is { } point =>
                new BrowseTransition(state, new BrowseEffect.Click(point)),
            PointerInput.Move move when At(move.Cell) is { } point =>
                new BrowseTransition(state, new BrowseEffect.Hover(point)),
            _ => Next(state),
        };
    }

    private static BrowseTransition Browse(BrowseState state, BrowseKey key, int height)
    {
        if (key is BrowseKey.Text { Value: 'v' })
        {
            return state.View == BrowseView.Picture
                ? Next(state.WithView(BrowseView.Outline))
                : Scroll(state.WithView(BrowseView.Picture), new PictureScroll.ToRow(state.Cursor));
        }

        return state.View == BrowseView.Picture && BrowsePicture(state, key, height) is { } transition
            ? transition
            : BrowseOutline(state, key, height);
    }

    /// <summary>Returns null for keys that mean the same in both views.</summary>
    private static BrowseTransition? BrowsePicture(BrowseState state, BrowseKey key, int height) =>
        key switch
        {
            BrowseKey.Named { Key: NamedKey.Down } or BrowseKey.Text { Value: 'j' } =>
                Scroll(state, new PictureScroll.Lines(1)),
            BrowseKey.Named { Key: NamedKey.Up } or BrowseKey.Text { Value: 'k' } =>
                Scroll(state, new PictureScroll.Lines(-1)),
            BrowseKey.Named { Key: NamedKey.PageDown } or BrowseKey.Text { Value: ' ' } =>
                Scroll(state, new PictureScroll.Pages(1)),
            BrowseKey.Named { Key: NamedKey.PageUp } => Scroll(state, new PictureScroll.Pages(-1)),
            BrowseKey.Named { Key: NamedKey.Home } or BrowseKey.Text { Value: 'g' } =>
                Scroll(state, new PictureScroll.Top()),
            BrowseKey.Named { Key: NamedKey.End } or BrowseKey.Text { Value: 'G' } =>
                Scroll(state, new PictureScroll.Bottom()),
            BrowseKey.Text { Value: ']' or '[' } or BrowseKey.Named { Key: NamedKey.Tab or NamedKey.ShiftTab } =>
                ScrollToCursor(BrowseOutline(state, key, height).State),
            _ => null,
        };

    private static BrowseTransition Scroll(BrowseState state, PictureScroll scroll) =>
        new(state, new BrowseEffect.ScrollPicture(scroll));

    private static BrowseTransition ScrollToCursor(BrowseState state) =>
        Scroll(state, new PictureScroll.ToRow(state.Cursor));

    private static BrowseTransition BrowseOutline(BrowseState state, BrowseKey key, int height)
    {
        var rows = state.Outline.Rows;
        return key switch
        {
            BrowseKey.Named { Key: NamedKey.Down } or BrowseKey.Text { Value: 'j' } =>
                Next(state.WithCursor(state.Cursor + 1, height)),
            BrowseKey.Named { Key: NamedKey.Up } or BrowseKey.Text { Value: 'k' } =>
                Next(state.WithCursor(state.Cursor - 1, height)),
            BrowseKey.Named { Key: NamedKey.PageDown } or BrowseKey.Text { Value: ' ' } =>
                Next(state.WithCursorAndScroll(state.Cursor + height, state.Scroll + height, height)),
            BrowseKey.Named { Key: NamedKey.PageUp } =>
                Next(state.WithCursorAndScroll(state.Cursor - height, state.Scroll - height, height)),
            BrowseKey.Named { Key: NamedKey.Home } or BrowseKey.Text { Value: 'g' } =>
                Next(state.WithCursor(0, height)),
            BrowseKey.Named { Key: NamedKey.End } or BrowseKey.Text { Value: 'G' } =>
                Next(state.WithCursor(rows.Count - 1, height)),
            BrowseKey.Text { Value: ']' } => Jump(state, height, +1, IsHeading),
            BrowseKey.Text { Value: '[' } => Jump(state, height, -1, IsHeading),
            BrowseKey.Named { Key: NamedKey.Tab } => Jump(state, height, +1, IsActionable),
            BrowseKey.Named { Key: NamedKey.ShiftTab } => Jump(state, height, -1, IsActionable),
            BrowseKey.Named { Key: NamedKey.Enter } => Enter(state),
            BrowseKey.Text { Value: 'o' } => Next(state.WithMode(new BrowseMode.EnteringUrl(""))),
            BrowseKey.Text { Value: 'b' } => new BrowseTransition(state, new BrowseEffect.Back()),
            BrowseKey.Text { Value: 'f' } => new BrowseTransition(state, new BrowseEffect.Forward()),
            BrowseKey.Text { Value: 'r' } => new BrowseTransition(state, new BrowseEffect.Reload()),
            BrowseKey.Text { Value: 'q' } => new BrowseTransition(state, new BrowseEffect.Quit()),
            _ => Next(state),
        };
    }

    private static BrowseTransition Next(BrowseState state) => new(state, null);

    private static bool IsHeading(OutlineRow row) => row.Kind is RowKind.Heading;

    private static bool IsActionable(OutlineRow row) => row.IsActionable;

    private static BrowseTransition Jump(BrowseState state, int height, int step, Func<OutlineRow, bool> match)
    {
        var rows = state.Outline.Rows;
        for (var i = state.Cursor + step; i >= 0 && i < rows.Count; i += step)
        {
            if (match(rows[i]))
            {
                return Next(state.WithCursor(i, height));
            }
        }

        return Next(state);
    }

    private static BrowseTransition Enter(BrowseState state)
    {
        if (state.SelectedRow is not { } row)
        {
            return Next(state);
        }

        return row.Kind switch
        {
            RowKind.Link or RowKind.Button or RowKind.Toggle =>
                new BrowseTransition(state, new BrowseEffect.Activate(state.Cursor)),
            RowKind.Field editable => Next(state.WithMode(new BrowseMode.EditingField(state.Cursor, editable.Value))),
            _ => Next(state),
        };
    }

    private static BrowseTransition EditText(
        BrowseState state,
        BrowseKey key,
        string buffer,
        Func<string, BrowseMode> withBuffer,
        Func<string, BrowseEffect?> commit) =>
        key switch
        {
            BrowseKey.Text text => Next(state.WithMode(withBuffer(buffer + text.Value))),
            BrowseKey.Named { Key: NamedKey.Backspace } =>
                Next(state.WithMode(withBuffer(RemoveLastTextElement(buffer)))),
            BrowseKey.Named { Key: NamedKey.Enter } =>
                new BrowseTransition(state.WithMode(BrowseMode.Browsing.Instance), commit(buffer)),
            BrowseKey.Named { Key: NamedKey.Escape } => Next(state.WithMode(BrowseMode.Browsing.Instance)),
            _ => Next(state),
        };

    private static string RemoveLastTextElement(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        var last = 0;
        for (var i = 0; i < text.Length; i += StringInfo.GetNextTextElementLength(text, i))
        {
            last = i;
        }

        return text[..last];
    }
}
