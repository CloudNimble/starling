// SPDX-License-Identifier: Apache-2.0
namespace Starling.Headless.Browse.Terminal;

internal enum NamedKey
{
    // Zero is the key that does the least: nothing while browsing, and a cancel while typing.
    Escape = 0,
    Up,
    Down,
    PageUp,
    PageDown,
    Home,
    End,
    Enter,
    Backspace,
    Tab,
    ShiftTab,
}

/// <summary>
/// A decoded key press. Printable keys stay raw text because their meaning
/// depends on the mode: <c>j</c> moves in the outline but is typed in a field.
/// </summary>
internal abstract record BrowseKey
{
    private BrowseKey()
    {
    }

    /// <summary>One UTF-16 unit; a surrogate pair arrives as two keys.</summary>
    internal sealed record Text(char Value) : BrowseKey;

    internal sealed record Named(NamedKey Key) : BrowseKey;
}

internal static class KeyDecoder
{
    /// <summary>Returns null for keys the browser does not use.</summary>
    internal static BrowseKey? Decode(ConsoleKeyInfo info)
    {
        switch (info.Key)
        {
            case ConsoleKey.UpArrow:
                return new BrowseKey.Named(NamedKey.Up);
            case ConsoleKey.DownArrow:
                return new BrowseKey.Named(NamedKey.Down);
            case ConsoleKey.PageUp:
                return new BrowseKey.Named(NamedKey.PageUp);
            case ConsoleKey.PageDown:
                return new BrowseKey.Named(NamedKey.PageDown);
            case ConsoleKey.Home:
                return new BrowseKey.Named(NamedKey.Home);
            case ConsoleKey.End:
                return new BrowseKey.Named(NamedKey.End);
            case ConsoleKey.Enter:
                return new BrowseKey.Named(NamedKey.Enter);
            case ConsoleKey.Escape:
                return new BrowseKey.Named(NamedKey.Escape);
            case ConsoleKey.Backspace:
                return new BrowseKey.Named(NamedKey.Backspace);
            case ConsoleKey.Tab:
                return new BrowseKey.Named(
                    (info.Modifiers & ConsoleModifiers.Shift) != 0 ? NamedKey.ShiftTab : NamedKey.Tab);
        }

        return info.KeyChar switch
        {
            '\r' or '\n' => new BrowseKey.Named(NamedKey.Enter),
            '\b' or '\u007F' => new BrowseKey.Named(NamedKey.Backspace),
            '\t' => new BrowseKey.Named(NamedKey.Tab),
            '\u001B' => new BrowseKey.Named(NamedKey.Escape),
            var c when !char.IsControl(c) => new BrowseKey.Text(c),
            _ => null,
        };
    }
}
