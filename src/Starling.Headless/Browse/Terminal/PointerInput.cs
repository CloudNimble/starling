// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;

namespace Starling.Headless.Browse.Terminal;

/// <summary>A screen cell, counted from 0 at the top left.</summary>
internal readonly record struct ScreenCell(int Column, int Row);

/// <summary>A mouse report the browser acts on.</summary>
internal abstract record PointerInput
{
    private PointerInput()
    {
    }

    /// <summary>The primary button went down.</summary>
    internal sealed record Click(ScreenCell Cell) : PointerInput;

    /// <summary>The pointer moved, with or without a button held.</summary>
    internal sealed record Move(ScreenCell Cell) : PointerInput;

    /// <summary>Positive scrolls down.</summary>
    internal sealed record Wheel(int Lines) : PointerInput;
}

/// <summary>
/// Splits the console key stream into keys and SGR mouse reports
/// (<c>ESC [ &lt; button ; column ; row M</c>). .NET passes an escape
/// sequence it does not know through one character at a time.
/// </summary>
internal sealed class TerminalInputDecoder
{
    private const char Escape = '\u001B';
    private const int MaxSequenceLength = 32;

    private readonly StringBuilder _sequence = new();
    private State _state;

    private enum State
    {
        Ground = 0,
        Escape,
        Sequence,
    }

    /// <summary>
    /// Takes one console key and returns the inputs it completes. A report
    /// arrives in one burst, so an Esc with nothing queued behind it is a key
    /// press. Unknown and malformed sequences are dropped, never typed.
    /// </summary>
    public IReadOnlyList<TerminalInput> Feed(ConsoleKeyInfo info, bool moreQueued)
    {
        var c = info.KeyChar;
        switch (_state)
        {
            case State.Escape when c == '[':
                _state = State.Sequence;
                _sequence.Clear();
                return [];
            case State.Escape:
                _state = State.Ground;
                return [new TerminalInput.Key(new BrowseKey.Named(NamedKey.Escape)), .. Decode(info, moreQueued)];
            case State.Sequence when c is >= '@' and <= '~':
                _state = State.Ground;
                return ParseSgrMouse(_sequence.ToString(), c) is { } pointer ? [new TerminalInput.Pointer(pointer)] : [];
            case State.Sequence:
                _sequence.Append(c);
                if (_sequence.Length > MaxSequenceLength)
                {
                    _state = State.Ground;
                }

                return [];
            default:
                return Decode(info, moreQueued);
        }
    }

    private IReadOnlyList<TerminalInput> Decode(ConsoleKeyInfo info, bool moreQueued)
    {
        if (info.KeyChar == Escape && moreQueued)
        {
            _state = State.Escape;
            return [];
        }

        return KeyDecoder.Decode(info) is { } key ? [new TerminalInput.Key(key)] : [];
    }

    /// <summary>Returns null for reports the browser ignores: releases, other buttons, sideways wheels.</summary>
    internal static PointerInput? ParseSgrMouse(string parameters, char final)
    {
        if (parameters.Length < 2 || parameters[0] != '<' || final is not ('M' or 'm'))
        {
            return null;
        }

        var parts = parameters[1..].Split(';');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var button)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var column)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var row)
            || column < 1
            || row < 1)
        {
            return null;
        }

        // The low two bits name the button; 4, 8 and 16 are Shift, Alt and Ctrl.
        const int MotionFlag = 32;
        const int WheelFlag = 64;
        var cell = new ScreenCell(column - 1, row - 1);
        if ((button & WheelFlag) != 0)
        {
            return (button & 3) switch
            {
                0 => new PointerInput.Wheel(-1),
                1 => new PointerInput.Wheel(1),
                _ => null,
            };
        }

        if ((button & MotionFlag) != 0)
        {
            return new PointerInput.Move(cell);
        }

        return final == 'M' && (button & 3) == 0 ? new PointerInput.Click(cell) : null;
    }
}
