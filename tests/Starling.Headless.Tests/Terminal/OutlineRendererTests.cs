// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Engine;
using Starling.Engine.Accessibility;
using Starling.Headless.Browse;
using Starling.Headless.Browse.Terminal;
using static Starling.Headless.Tests.Terminal.SampleOutlines;

namespace Starling.Headless.Tests.Terminal;

[TestClass]
public sealed class OutlineRendererTests
{
    private static string[] Text(IReadOnlyList<FrameLine> frame) => [.. frame.Select(static l => l.Text)];

    [TestMethod]
    public void Renders_title_rows_and_status_with_markers()
    {
        var state = BrowseState.Create(Page()).WithStatus("Ready");

        var frame = OutlineRenderer.Render(state, new TerminalSize(60, 12));

        Text(frame).Should().Equal(
            "Example — https://example.test/",
            "> # Welcome",
            "    Intro text",
            "    [link] About us",
            "  ## Sign up",
            "    [field] Email: a@b.test",
            "    [x] Subscribe",
            "    ( ) Weekly",
            "    [button] Send",
            "  Fine print",
            "  ### Footer",
            "Ready");
    }

    [TestMethod]
    public void Only_the_selected_row_is_reverse_video()
    {
        var state = BrowseState.Create(Page()).WithCursor(2, 4);

        var frame = OutlineRenderer.Render(state, new TerminalSize(40, 6));

        frame.Select(static l => l.Style).Should().Equal(
            LineStyle.Plain, LineStyle.Plain, LineStyle.Plain, LineStyle.Reverse, LineStyle.Plain, LineStyle.Plain);
        frame[3].Text.Should().Be(">   [link] About us");
    }

    [TestMethod]
    public void Shows_only_the_scrolled_window_and_pads_past_the_end()
    {
        var scrolled = BrowseState.Create(Page()).WithCursor(9, 4);
        Text(OutlineRenderer.Render(scrolled, new TerminalSize(40, 6)))[1..5].Should().Equal(
            "    ( ) Weekly",
            "    [button] Send",
            "  Fine print",
            "> ### Footer");

        var shortPage = BrowseState.Create(Numbered(2));
        Text(OutlineRenderer.Render(shortPage, new TerminalSize(40, 6))).Should().Equal(
            "Numbers — https://example.test/", "> Row 0", "  Row 1", "", "", "");
    }

    [TestMethod]
    public void Truncates_by_text_elements_without_splitting_surrogate_pairs()
    {
        var outline = new PageOutline("", "u", [Row(AccessibilityRole.Paragraph, "ab😀cdef")]);

        var frame = OutlineRenderer.Render(BrowseState.Create(outline), new TerminalSize(5, 3));

        frame[1].Text.Should().Be("> ab😀");
    }

    [TestMethod]
    public void Control_characters_in_page_text_become_spaces()
    {
        var outline = new PageOutline("T\u001B[2J", "u", [Row(AccessibilityRole.Link, "a\nb\u009Bc", RowKind.Link.Instance)]);

        var lines = Text(OutlineRenderer.Render(BrowseState.Create(outline), new TerminalSize(40, 3)));

        lines[0].Should().Be("T [2J — u");
        lines[1].Should().Be("> [link] a b c");
    }

    [TestMethod]
    public void Field_prompt_shows_label_and_buffer_tail()
    {
        var editing = BrowseState.Create(Page()).WithCursor(4, 4).WithMode(new BrowseMode.EditingField(4, "hello"));
        OutlineRenderer.Render(editing, new TerminalSize(40, 6))[^1].Text.Should().Be("Email: hello");

        var url = BrowseState.Create(Page()).WithMode(new BrowseMode.EnteringUrl("https://long.example.test/path"));
        OutlineRenderer.Render(url, new TerminalSize(15, 6))[^1].Text.Should().Be("URL: .test/path");
    }

    [TestMethod]
    public void Unchecked_checkbox_checked_radio_and_unnamed_fallbacks()
    {
        OutlineRenderer.FormatRow(Row(AccessibilityRole.CheckBox, "A", new RowKind.Toggle(false))).Should().Be("[ ] A");
        OutlineRenderer.FormatRow(Row(AccessibilityRole.RadioButton, "B", new RowKind.Toggle(true))).Should().Be("(*) B");
        OutlineRenderer.FormatRow(Row(AccessibilityRole.Heading, "H", new RowKind.Heading(6), depth: 2)).Should().Be("    ###### H");
        OutlineRenderer.FormatRow(Row(AccessibilityRole.Generic, "Clickable", RowKind.Button.Instance)).Should().Be("[button] Clickable");
        OutlineRenderer.FormatRow(Row(AccessibilityRole.TextField, "Q", new RowKind.Field(""))).Should().Be("[field] Q: ");
    }

    [TestMethod]
    public void Frame_never_has_more_lines_than_the_terminal()
    {
        var frame = OutlineRenderer.Render(BrowseState.Create(Page()), new TerminalSize(0, 1));

        frame.Should().HaveCount(1);
        frame.Should().OnlyContain(static l => l.Text.Length == 0);
    }

    [TestMethod]
    public void Ansi_frame_marks_the_reverse_line_and_ends_without_a_newline()
    {
        FrameLine[] frame = [new("top", LineStyle.Plain), new("> sel", LineStyle.Reverse), new("end", LineStyle.Plain)];

        var ansi = AnsiFrame.Compose(frame);

        ansi.Should().Be("\u001B[H\u001B[Ktop\r\n\u001B[K\u001B[7m> sel\u001B[0m\r\n\u001B[Kend");
    }

    [TestMethod]
    public void Picture_view_leaves_the_rows_blank_and_names_the_selected_row_on_the_bottom_line()
    {
        var state = BrowseState.Create(SampleOutlines.Page()).WithCursor(2, 6).WithView(BrowseView.Picture);

        var frame = OutlineRenderer.Render(state, new TerminalSize(40, 8));

        frame.Skip(1).Take(6).Should().OnlyContain(static line => line.Text.Length == 0);
        frame[^1].Text.Should().Be("[link] About us");
        OutlineRenderer.Render(state.WithStatus("Row 2 is disabled."), new TerminalSize(40, 8))[^1].Text
            .Should().Be("Row 2 is disabled.");
    }

    [TestMethod]
    public void Picture_box_keeps_the_picture_shape_inside_the_rows_between_title_and_status()
    {
        // 1280x800 on cells twice as tall as wide: 16 columns per 5 rows.
        PictureBox.Fit(new TerminalSize(160, 60), 1280, 800).Should().Be(new PictureBox(160, 50));
        PictureBox.Fit(new TerminalSize(160, 27), 1280, 800).Should().Be(new PictureBox(80, 25));
        PictureBox.Fit(new TerminalSize(160, 2), 1280, 800).Should().BeNull();
    }

    [TestMethod]
    public void The_page_viewport_fills_the_picture_area_exactly()
    {
        foreach (var size in new[] { new TerminalSize(160, 60), new TerminalSize(80, 24), new TerminalSize(237, 71), new TerminalSize(1, 3) })
        {
            var viewport = PictureBox.Viewport(size);

            PictureBox.Fit(size, viewport.Width, viewport.Height).Should().Be(new PictureBox(size.Columns, size.Rows - 2));
        }

        PictureBox.Viewport(new TerminalSize(160, 60)).Should().Be(new ViewportSize(1280, 928));
        PictureBox.Viewport(new TerminalSize(0, 1)).Should().Be(new ViewportSize(8, 16));
    }

    [TestMethod]
    public void Point_at_maps_a_cell_centre_below_the_title_bar_onto_the_picture()
    {
        var box = new PictureBox(160, 50);

        box.PointAt(new ScreenCell(0, 1), 1280, 800).Should().Be(new PicturePoint(4, 8));
        box.PointAt(new ScreenCell(159, 50), 1280, 800).Should().Be(new PicturePoint(1276, 792));
        box.PointAt(new ScreenCell(0, 0), 1280, 800).Should().BeNull();
        box.PointAt(new ScreenCell(0, 51), 1280, 800).Should().BeNull();
        box.PointAt(new ScreenCell(160, 1), 1280, 800).Should().BeNull();
    }

    [TestMethod]
    public void Picture_bytes_carry_the_whole_png_in_chunks_with_the_box_on_the_first()
    {
        var png = Enumerable.Range(0, 10_000).Select(static i => (byte)i).ToArray();
        var text = AnsiFrame.ComposePicture(new PlacedPicture(new PagePicture(png, 1280, 800), new PictureBox(80, 25)));

        var chunks = text.Split("\u001B_G", StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(static c => c[..c.IndexOf("\u001B\\", StringComparison.Ordinal)].Split(';')).ToArray();
        chunks[0][0].Should().Be("a=T,f=100,i=1,q=2,C=1,c=80,r=25,m=1");
        chunks[^1][0].Should().Be("m=0");
        chunks.Should().OnlyContain(static c => c[1].Length <= 4096);
        Convert.FromBase64String(string.Concat(chunks.Select(static c => c[1]))).Should().Equal(png);
    }
}
