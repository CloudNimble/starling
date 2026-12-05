// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Headless.Browse.Terminal;

namespace Starling.Headless.Tests.Terminal;

[TestClass]
public sealed class TerminalInputDecoderTests
{
    // Feeds text the way .NET delivers an escape sequence it does not know: one
    // character at a time, with the rest of the burst already waiting.
    private static List<TerminalInput> Feed(TerminalInputDecoder decoder, string text)
    {
        var inputs = new List<TerminalInput>();
        for (var i = 0; i < text.Length; i++)
        {
            var info = new ConsoleKeyInfo(text[i], 0, shift: false, alt: false, control: false);
            inputs.AddRange(decoder.Feed(info, moreQueued: i < text.Length - 1));
        }

        return inputs;
    }

    private static TerminalInput.Pointer Pointer(PointerInput pointer) => new(pointer);

    private static TerminalInput.Key Key(BrowseKey key) => new(key);

    [TestMethod]
    public void A_left_press_is_a_click_at_the_zero_based_cell_and_its_release_is_ignored()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001B[<0;10;5M\u001B[<0;10;5m");

        inputs.Should().Equal(Pointer(new PointerInput.Click(new ScreenCell(9, 4))));
    }

    [TestMethod]
    public void Motion_with_or_without_a_button_is_a_move()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001B[<35;12;7M\u001B[<32;3;4M");

        inputs.Should().Equal(
            Pointer(new PointerInput.Move(new ScreenCell(11, 6))),
            Pointer(new PointerInput.Move(new ScreenCell(2, 3))));
    }

    [TestMethod]
    public void Wheel_up_and_down_scroll_and_other_buttons_are_ignored()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001B[<64;1;1M\u001B[<65;1;1M\u001B[<66;1;1M\u001B[<2;1;1M\u001B[<1;1;1M");

        inputs.Should().Equal(Pointer(new PointerInput.Wheel(-1)), Pointer(new PointerInput.Wheel(1)));
    }

    [TestMethod]
    public void Keys_around_a_report_still_arrive_as_keys()
    {
        var inputs = Feed(new TerminalInputDecoder(), "j\u001B[<0;1;2Mk");

        inputs.Should().Equal(
            Key(new BrowseKey.Text('j')),
            Pointer(new PointerInput.Click(new ScreenCell(0, 1))),
            Key(new BrowseKey.Text('k')));
    }

    [TestMethod]
    public void A_lone_escape_is_a_key_press()
    {
        var decoder = new TerminalInputDecoder();
        var escape = new ConsoleKeyInfo('\u001B', ConsoleKey.Escape, shift: false, alt: false, control: false);

        decoder.Feed(escape, moreQueued: false).Should().Equal(Key(new BrowseKey.Named(NamedKey.Escape)));
    }

    [TestMethod]
    public void An_escape_followed_by_a_key_gives_both()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001Bx");

        inputs.Should().Equal(Key(new BrowseKey.Named(NamedKey.Escape)), Key(new BrowseKey.Text('x')));
    }

    [TestMethod]
    public void Unknown_and_malformed_sequences_are_dropped_not_typed()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001B[200~\u001B[<0;0;5M\u001B[<0;1Mz");

        inputs.Should().Equal(Key(new BrowseKey.Text('z')));
    }

    [TestMethod]
    public void A_graphics_reply_is_one_input_and_none_of_it_is_typed()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001B_Gi=2;OK\u001B\\\u001B_Gi=1;EINVAL: invalid data\u001B\\q");

        inputs.Should().Equal(
            new TerminalInput.GraphicsReply(2, Ok: true),
            new TerminalInput.GraphicsReply(1, Ok: false),
            Key(new BrowseKey.Text('q')));
    }

    [TestMethod]
    public void A_graphics_reply_ends_at_a_backslash_whose_escape_the_console_dropped()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001B_Gi=1;ENOENT: image not found\\j");

        inputs.Should().Equal(new TerminalInput.GraphicsReply(1, Ok: false), Key(new BrowseKey.Text('j')));
    }

    [TestMethod]
    public void A_graphics_reply_split_across_two_reads_is_still_one_input()
    {
        var decoder = new TerminalInputDecoder();

        var inputs = Feed(decoder, "\u001B_Gi=1;EINV");
        inputs.AddRange(Feed(decoder, "AL: x\\"));

        inputs.Should().Equal(new TerminalInput.GraphicsReply(1, Ok: false));
    }

    [TestMethod]
    public void A_mouse_report_after_a_graphics_reply_still_arrives()
    {
        var inputs = Feed(new TerminalInputDecoder(), "\u001B_Gi=1;ENOENT\u001B\\\u001B[<0;10;5M");

        inputs.Should().Equal(
            new TerminalInput.GraphicsReply(1, Ok: false),
            Pointer(new PointerInput.Click(new ScreenCell(9, 4))));
    }
}
