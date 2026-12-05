// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;
using System.Threading.Channels;

namespace Starling.Headless.Browse.Terminal;

internal abstract record TerminalInput
{
    private TerminalInput()
    {
    }

    internal sealed record Key(BrowseKey Value) : TerminalInput;

    internal sealed record Resized(TerminalSize Size) : TerminalInput;

    internal sealed record Pointer(PointerInput Value) : TerminalInput;
}

internal sealed record PlacedPicture(PagePicture Picture, PictureBox Box);

/// <summary>Writes frames to a terminal's output and tracks what it shows.</summary>
internal sealed class TerminalScreen(Stream output)
{
    private bool _entered;
    private PlacedPicture? _shown;

    /// <summary>Switches to the alternate screen and hides the cursor.</summary>
    public void Enter()
    {
        _entered = true;
        Write(AnsiFrame.EnterSequence);
    }

    /// <summary>Undoes <see cref="Enter"/>. Does nothing when Enter was not called.</summary>
    public void Leave()
    {
        if (!_entered)
        {
            return;
        }

        _entered = false;
        Write((_shown is null ? "" : AnsiFrame.ClearPicturesSequence) + AnsiFrame.LeaveSequence + ProgramStatus.Clear);
        _shown = null;
    }

    /// <summary>Draws the text frame, then <paramref name="picture"/> over its rows when there is one.</summary>
    public void Draw(IReadOnlyList<FrameLine> frame, PlacedPicture? picture)
    {
        // The terminal keeps a picture until told otherwise, so an unchanged one is not sent again.
        // Mouse reports are on only while a picture shows, so text selection works in the outline.
        var clear = _shown is not null && picture is null
            ? AnsiFrame.ClearPicturesSequence + AnsiFrame.PointerOffSequence
            : "";
        var draw = picture is null || picture == _shown ? "" : AnsiFrame.ComposePicture(picture);
        var pointerOn = _shown is null && picture is not null ? AnsiFrame.PointerOnSequence : "";
        Write(clear + AnsiFrame.Compose(frame) + draw + pointerOn);
        _shown = picture;
    }

    /// <summary>Sends a Program Status Protocol report built by <see cref="ProgramStatus"/>.</summary>
    public void Report(string report) => Write(report);

    private void Write(string text)
    {
        output.Write(Encoding.UTF8.GetBytes(text));
        output.Flush();
    }
}

internal static class AnsiFrame
{
    // Kitty graphics protocol. q=2 silences replies, which would arrive as key presses.
    public const string ClearPicturesSequence = "\u001B_Ga=d,d=A,q=2\u001B\\";
    private const int PictureChunkChars = 4096;

    public const string EnterSequence = "\u001B[?1049h\u001B[?7l\u001B[?25l\u001B[2J";
    public const string LeaveSequence = PointerOffSequence + "\u001B[0m\u001B[?25h\u001B[?7h\u001B[?1049l";

    // Press (1000), drag (1002) and any-motion (1003) tracking with SGR
    // coordinates (1006). A terminal without 1003 still reports clicks.
    public const string PointerOnSequence = "\u001B[?1000h\u001B[?1002h\u001B[?1003h\u001B[?1006h";
    public const string PointerOffSequence = "\u001B[?1003l\u001B[?1002l\u001B[?1000l\u001B[?1006l";

    /// <summary>
    /// Builds the bytes for one frame. Lines are overwritten in place rather
    /// than clearing the screen first, so the terminal never shows a blank frame.
    /// Each line is erased before it is written: erasing after a full-width
    /// line would also erase the last column, where the cursor stops.
    /// </summary>
    public static string Compose(IReadOnlyList<FrameLine> frame)
    {
        var builder = new StringBuilder("\u001B[H");
        for (var i = 0; i < frame.Count; i++)
        {
            var line = frame[i];
            builder.Append("\u001B[K");
            if (line.Style == LineStyle.Reverse)
            {
                builder.Append("\u001B[7m").Append(line.Text).Append("\u001B[0m");
            }
            else
            {
                builder.Append(line.Text);
            }

            // A newline after the bottom row would scroll the screen up.
            if (i < frame.Count - 1)
            {
                builder.Append("\r\n");
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Builds the bytes that draw <paramref name="picture"/> from the second
    /// screen line. Sending the same image id again replaces the last picture.
    /// </summary>
    public static string ComposePicture(PlacedPicture picture)
    {
        var data = Convert.ToBase64String(picture.Picture.Png);
        var builder = new StringBuilder(data.Length + 256)
            .Append(CultureInfo.InvariantCulture, $"\u001B[{PictureBox.TopRow + 1};1H");
        for (var offset = 0; offset < data.Length; offset += PictureChunkChars)
        {
            var length = Math.Min(PictureChunkChars, data.Length - offset);
            builder.Append("\u001B_G");
            if (offset == 0)
            {
                // C=1 leaves the cursor in place, so the picture cannot scroll the screen.
                builder.Append(CultureInfo.InvariantCulture,
                    $"a=T,f=100,i=1,q=2,C=1,c={picture.Box.Columns},r={picture.Box.Rows},");
            }

            builder.Append(offset + length < data.Length ? "m=1;" : "m=0;")
                .Append(data, offset, length)
                .Append("\u001B\\");
        }

        return builder.ToString();
    }
}

internal static class BrowseLoop
{
    public const string LoadingStatus = "Loading…";

    /// <summary>
    /// Runs the browser until the user quits, then returns <see cref="BrowseApp.ExitQuit"/>.
    /// <paramref name="size"/> is the terminal size at the start; later sizes
    /// arrive as <see cref="TerminalInput.Resized"/>. Cancellation surfaces as
    /// <see cref="OperationCanceledException"/>. The screen is left on every
    /// exit path. The driver is not disposed.
    /// </summary>
    public static async Task<int> RunAsync(
        PageDriver driver,
        TerminalScreen screen,
        ChannelReader<TerminalInput> input,
        TerminalSize size,
        string startUrl,
        BrowseView startView,
        CancellationToken ct)
    {
        try
        {
            screen.Enter();
            var state = BrowseState.Create(new PageOutline("", startUrl, [])).WithView(startView);
            await driver.ResizeAsync(PictureBox.Viewport(size), ct).WaitAsync(ct);
            state = await RunEffectAsync(driver, screen, state, new BrowseEffect.OpenUrl(startUrl), size, ct);
            var picture = await CurrentPictureAsync(driver, state, ct);
            var placed = Draw(screen, state, picture, size);
            TerminalInput? pending = null;

            while (true)
            {
                var next = pending ?? await input.ReadAsync(ct);
                (next, pending) = Coalesce(input, next);
                switch (next)
                {
                    case TerminalInput.Resized resized:
                        size = resized.Size;
                        state = state.WithCursor(state.Cursor, OutlineRenderer.ViewportHeight(size));
                        if (await driver.ResizeAsync(PictureBox.Viewport(size), ct).WaitAsync(ct) is { } relaid)
                        {
                            state = Apply(state, relaid, toTop: false, size);
                            picture = await CurrentPictureAsync(driver, state, ct);
                        }

                        break;
                    case TerminalInput.Key key:
                        var (reduced, effect) = BrowseReducer.Reduce(state, key.Value, OutlineRenderer.ViewportHeight(size));
                        (state, picture, var quit) = await HandleAsync(driver, screen, reduced, effect, picture, placed, size, ct);
                        if (quit)
                        {
                            return BrowseApp.ExitQuit;
                        }

                        break;
                    case TerminalInput.Pointer pointer:
                        (reduced, effect) = BrowseReducer.ReducePointer(state, pointer.Value, placed);
                        (state, picture, _) = await HandleAsync(driver, screen, reduced, effect, picture, placed, size, ct);
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown input {next}.");
                }

                placed = Draw(screen, state, picture, size);
            }
        }
        finally
        {
            screen.Leave();
        }
    }

    private static async Task<(BrowseState State, PagePicture? Picture, bool Quit)> HandleAsync(
        PageDriver driver,
        TerminalScreen screen,
        BrowseState next,
        BrowseEffect? effect,
        PagePicture? picture,
        PlacedPicture? placed,
        TerminalSize size,
        CancellationToken ct)
    {
        switch (effect)
        {
            case BrowseEffect.Quit:
                return (next, picture, true);
            case null:
                return (next, picture, false);
            case BrowseEffect.ScrollPicture scroll:
                return (next, await TakePictureAsync(driver, scroll.Scroll, ct), false);
            case BrowseEffect.Hover hover:
                if (await driver.HoverAsync(hover.Point, ct).WaitAsync(ct) is not { } changed)
                {
                    return (next, picture, false);
                }

                var hovered = Apply(next, changed, toTop: false, size);
                return (hovered, await CurrentPictureAsync(driver, hovered, ct), false);
            case BrowseEffect.Click click:
                var clicked = await ClickAsync(driver, screen, next, click.Point, placed, size, ct);
                return (clicked, await CurrentPictureAsync(driver, clicked, ct), false);
            default:
                var driven = await RunEffectAsync(driver, screen, next, effect, size, ct);
                return (driven, await CurrentPictureAsync(driver, driven, ct), false);
        }
    }

    /// <summary>
    /// Merges a run of waiting pointer moves or size changes into the last one
    /// and wheel notches into one scroll, so a fast mouse or a window drag does
    /// not queue a picture per step. Returns the first input that does not
    /// merge as pending.
    /// </summary>
    private static (TerminalInput Input, TerminalInput? Pending) Coalesce(ChannelReader<TerminalInput> reader, TerminalInput input)
    {
        while (input is TerminalInput.Resized or TerminalInput.Pointer { Value: PointerInput.Move or PointerInput.Wheel }
            && reader.TryRead(out var next))
        {
            switch (input, next)
            {
                case (TerminalInput.Resized, TerminalInput.Resized):
                case (TerminalInput.Pointer { Value: PointerInput.Move }, TerminalInput.Pointer { Value: PointerInput.Move }):
                    input = next;
                    break;
                case (TerminalInput.Pointer { Value: PointerInput.Wheel a }, TerminalInput.Pointer { Value: PointerInput.Wheel b }):
                    input = new TerminalInput.Pointer(new PointerInput.Wheel(a.Lines + b.Lines));
                    break;
                default:
                    return (input, next);
            }
        }

        return (input, null);
    }

    private static async Task<BrowseState> ClickAsync(
        PageDriver driver,
        TerminalScreen screen,
        BrowseState state,
        PicturePoint point,
        PlacedPicture? placed,
        TerminalSize size,
        CancellationToken ct)
    {
        // Keeping the picture up holds mouse reporting on while the button is down.
        screen.Draw(OutlineRenderer.Render(state.WithStatus(LoadingStatus), size), placed);
        screen.Report(ProgramStatus.Working("Loading page"));
        var result = await driver.ClickAsync(point, ct).WaitAsync(ct);
        screen.Report(ProgramStatus.Idle);
        var height = OutlineRenderer.ViewportHeight(size);
        return result switch
        {
            ClickResult.Done done => Apply(state, done.Result, toTop: false, size),
            ClickResult.EditRow edit => state
                .WithOutline(edit.Outline, toTop: false, height)
                .WithCursor(edit.Row, height)
                .WithStatus("")
                .WithMode(new BrowseMode.EditingField(edit.Row, edit.Outline.Rows[edit.Row].FieldText)),
            _ => throw new InvalidOperationException($"Unknown result {result}."),
        };
    }

    private static Task<PagePicture?> TakePictureAsync(PageDriver driver, PictureScroll scroll, CancellationToken ct) =>
        driver.PictureAsync(scroll, ct).WaitAsync(ct);

    private static async Task<PagePicture?> CurrentPictureAsync(PageDriver driver, BrowseState state, CancellationToken ct) =>
        state.View == BrowseView.Picture
            ? await TakePictureAsync(driver, new PictureScroll.Stay(), ct)
            : null;

    /// <summary>Returns where the picture went, or null when none is shown.</summary>
    private static PlacedPicture? Draw(TerminalScreen screen, BrowseState state, PagePicture? picture, TerminalSize size)
    {
        var placed = state.View == BrowseView.Picture
            && picture is not null
            && PictureBox.Fit(size, picture.Width, picture.Height) is { } box
                ? new PlacedPicture(picture, box)
                : null;
        screen.Draw(OutlineRenderer.Render(state, size), placed);
        return placed;
    }

    private static async Task<BrowseState> RunEffectAsync(
        PageDriver driver,
        TerminalScreen screen,
        BrowseState state,
        BrowseEffect effect,
        TerminalSize size,
        CancellationToken ct)
    {
        screen.Draw(OutlineRenderer.Render(state.WithStatus(LoadingStatus), size), null);

        screen.Report(ProgramStatus.Working(effect is BrowseEffect.OpenUrl open ? $"Loading {open.Url}" : "Loading page"));

        // WaitAsync keeps Ctrl+C responsive even if the driver ignores the token.
        var result = await Drive(driver, effect, ct).WaitAsync(ct);
        screen.Report(ProgramStatus.Idle);
        return Apply(state, result, toTop: effect is BrowseEffect.OpenUrl, size);
    }

    /// <summary>Shows a driver result. A new URL always starts at the top of the outline.</summary>
    private static BrowseState Apply(BrowseState state, DriveResult result, bool toTop, TerminalSize size) =>
        result switch
        {
            DriveResult.Loaded loaded => state
                .WithOutline(
                    loaded.Outline,
                    toTop: toTop || loaded.Outline.Url != state.Outline.Url,
                    OutlineRenderer.ViewportHeight(size))
                .WithStatus(""),
            DriveResult.Failed failed => state.WithStatus(failed.Message),
            _ => throw new InvalidOperationException($"Unknown result {result}."),
        };

    private static Task<DriveResult> Drive(PageDriver driver, BrowseEffect effect, CancellationToken ct) =>
        effect switch
        {
            BrowseEffect.OpenUrl open => driver.OpenAsync(open.Url, ct),
            BrowseEffect.Activate activate => driver.ActivateAsync(activate.Row, ct),
            BrowseEffect.SetText set => driver.SetTextAsync(set.Row, set.Text, ct),
            BrowseEffect.Back => driver.BackAsync(ct),
            BrowseEffect.Forward => driver.ForwardAsync(ct),
            BrowseEffect.Reload => driver.ReloadAsync(ct),
            _ => throw new InvalidOperationException($"Effect {effect} is not a driver call."),
        };
}
