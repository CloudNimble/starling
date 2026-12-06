// SPDX-License-Identifier: Apache-2.0
using System.Text;
using AwesomeAssertions;

namespace Starling.Engine.Tests;

/// <summary>A frame after a hover or class change that restyles paint alone equals a full paint of
/// the same state, whatever the changed style paints past its box.</summary>
[TestClass]
public sealed class RetainedFrameRepaintTests
{
    [TestMethod]
    [DataRow("li:hover { background-color: rgb(230, 230, 250); color: rgb(0, 0, 255) }")]
    [DataRow("li:hover { outline: 6px solid rgb(255, 0, 0); outline-offset: 4px }")]
    [DataRow("li:hover { box-shadow: 0 0 12px rgb(255, 0, 0) }")]
    [DataRow("li:hover { text-decoration-line: underline; visibility: visible }")]
    [DataRow("li { white-space: nowrap; width: 40px } li:hover { color: rgb(255, 0, 0) }")]
    [DataRow("li { position: relative } li:hover { z-index: 2; background-color: rgb(0, 160, 0); top: 0 }")]
    [DataRow("li:hover { opacity: 0.4 } li:hover span { color: rgb(255, 0, 0) }")]
    [DataRow("ul { transform: rotate(4deg) translateX(20px) } li:hover { background-color: rgb(250, 200, 0) }")]
    [DataRow("li:hover::before { content: '> ' } li:hover { color: rgb(0, 0, 255) }")]
    [DataRow("li:hover + li { background-color: rgb(200, 0, 200) }")]
    [DataRow("body { margin: 0 60px 60px 0; height: 150px; overflow: hidden } body:hover { background-color: rgb(0, 120, 200) }")]
    [DataRow("html { margin: 0 30px 30px 0 } body { margin: 0 40px 40px 0; height: 150px; overflow: hidden } body:hover { background-color: rgb(0, 120, 200) }")]
    [DataRow("li { font-size: 48px; line-height: 56px } ul { transform: rotate(7deg) } li:hover { color: rgb(200, 0, 0) }")]
    [DataRow("li { font-size: 48px; line-height: 56px } ul { transform: rotate(7deg) } li:hover { color: rgb(200, 0, 0) }", 1.5)]
    [DataRow("li { font-size: 48px; line-height: 56px } ul { transform: rotate(-11deg) } li:hover { color: rgb(200, 0, 0) }", 2.0)]
    [DataRow("li:hover { outline: 3px dashed rgb(255, 0, 0); background-color: rgb(250, 250, 0) }", 1.5)]
    [DataRow("@keyframes k { to { background-color: rgb(255, 255, 255) } } li:nth-child(5) { animation: k 1s linear infinite } li:hover { color: rgb(0, 0, 255) }")]
    [DataRow("@keyframes k { to { background-color: rgb(255, 255, 255) } } li:nth-child(5) { animation: k 1s linear infinite } li:hover { color: rgb(0, 0, 255) }", 1.0, 16)]
    [DataRow("li { transition: background-color 200ms linear } li:hover { background-color: rgb(250, 200, 0) }")]
    [DataRow("li { transition: background-color 200ms linear } li:hover { background-color: rgb(250, 200, 0) }", 1.0, 50)]
    [DataRow("@property --c { syntax: '<color>'; inherits: true; initial-value: rgb(0, 0, 0) } @keyframes c { to { --c: rgb(255, 0, 0) } } ul { animation: c 1s linear infinite } span { background-color: var(--c) } li:hover { color: rgb(0, 0, 255) }")]
    [DataRow("@property --c { syntax: '<color>'; inherits: true; initial-value: rgb(0, 0, 0) } @keyframes c { to { --c: rgb(255, 0, 0) } } ul { animation: c 1s linear infinite } span { background-color: var(--c) } li:hover { color: rgb(0, 0, 255) }", 1.0, 16)]
    [DataRow("li:hover { background-color: rgb(230, 230, 250); color: rgb(0, 0, 255) }", 1.0, 0, "dialog")]
    [DataRow("li:hover { outline: 6px solid rgb(255, 0, 0); outline-offset: 4px }", 1.5, 0, "dialog")]
    [DataRow("li:hover { box-shadow: 0 0 12px rgb(255, 0, 0) }", 1.0, 0, "popover")]
    [DataRow("li:hover { background-color: rgb(230, 230, 250); color: rgb(0, 0, 255) }", 1.0, 0, "over")]
    public async Task A_frame_after_a_hover_move_matches_a_full_paint(string rule, double scale = 1, int advanceMs = 0, string container = "")
    {
        var html = new StringBuilder("<!doctype html><style>body { margin: 0; font: 16px/20px sans-serif } ul { margin: 0; padding: 8px }")
            .Append("#over { inset: 40px auto auto 60px; margin: 0; width: 80px; height: 90px; background: rgb(200, 240, 200) }")
            .Append(rule).Append("</style>")
            .Append(container switch
            {
                "dialog" => "<dialog id=top>",
                "popover" => "<div id=top popover>",
                "over" => "<div id=over popover>over</div>",
                _ => "",
            })
            .Append("<ul>");
        for (var i = 0; i < 12; i++)
        {
            html.Append("<li>item number ").Append(i).Append(" <span>tail</span></li>");
        }

        var path = Path.Combine(Path.GetTempPath(), "starling-retained-repaint-" + Guid.NewGuid() + ".html");
        html.Append("</ul><p>after</p>").Append(container switch
        {
            "dialog" => "</dialog><script>document.getElementById('top').showModal()</script>",
            "popover" => "</div><script>document.getElementById('top').showPopover()</script>",
            "over" => "<script>document.getElementById('over').showPopover()</script>",
            _ => "",
        });
        await File.WriteAllTextAsync(path, html.ToString());
        await using var session = new PageSession(new RenderOptions(new ViewportSize(300, 300), 16) { DeviceScaleFactor = scale });
        try
        {
            (await session.NavigateAsync(new Uri(path).AbsoluteUri)).IsOk.Should().BeTrue();
        }
        finally
        {
            File.Delete(path);
        }

        using (await session.RenderAsync())
        {
        }

        var root = (await session.LaidOutPageAsync()).Root;

        foreach (var y in new double[] { 30, 50, 70, 70, 150, 290, 30 })
        {
            await session.MoveAsync(20, y);
            if (advanceMs > 0)
            {
                await session.AdvanceAsync(advanceMs);
            }

            using var frame = await session.RenderAsync();
            await session.SetDeviceScaleAsync(scale);
            using var full = await session.RenderAsync();
            frame.Rgba.Should().Equal(full.Rgba, $"the frame after hovering at y {y} matches a full paint");
        }

        if (container.Length > 0)
        {
            (await session.LaidOutPageAsync()).Root.Should().BeSameAs(root, "hovering in or beside the top layer keeps the retained tree");
        }
    }
}
