// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Image;
using Starling.Html;
using Starling.Layout;
using Starling.Layout.Text;
using Starling.Paint.DisplayList;
using Starling.Spec;
using Starling.Css.PropertiesValues;
using LayoutRect = Starling.Layout.Rect;
using LayoutSize = Starling.Layout.Size;
using StyleEngine = Starling.Css.Cascade.StyleEngine;

namespace Starling.Paint.Tests;

/// <summary>
/// Compositing and Blending 1 <c>mix-blend-mode</c> and <c>isolation</c> on the
/// CPU viewport path. Expected pixels come from the spec's blend functions and
/// its general compositing formula for a source of rgb(200, 100, 50) over a
/// backdrop of rgb(100, 150, 200), rounded to bytes.
/// </summary>
[TestClass]
public sealed class BlendModePaintTests
{
    private const string MixBlendModeUrl = "https://www.w3.org/TR/compositing-1/#mix-blend-mode";
    private const string IsolationUrl = "https://www.w3.org/TR/compositing-1/#isolation";
    private const string Backdrop = "#6496c8";
    private const string Source = "#c86432";

    private static RenderedBitmap Paint(string body)
        => Paint(body, new LayoutRect(0, 0, 200, 100), 1f);

    private static RenderedBitmap Paint(string body, LayoutRect viewport, float scale)
    {
        var document = HtmlParser.Parse($"<body style='margin:0;background:#fff'>{body}</body>");
        var root = new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance)
            .LayoutDocument(document, new LayoutSize(200, 200));
        return new Painter().PaintCpuViewport(root, viewport, scale);
    }

    private static DisplayList.DisplayList Build(string body)
    {
        var document = HtmlParser.Parse($"<body style='margin:0;background:#fff'>{body}</body>");
        var root = new LayoutEngine(new StyleEngine(new CustomPropertyRegistry()), DefaultTextMeasurer.Instance)
            .LayoutDocument(document, new LayoutSize(200, 100));
        return new DisplayListBuilder().Build(root);
    }

    private static void ShouldBeNear(RenderedBitmap bmp, int x, int y, int r, int g, int b, string because)
    {
        var i = ((y * bmp.Width) + x) * 4;
        var actual = (R: (int)bmp.Rgba[i], G: (int)bmp.Rgba[i + 1], B: (int)bmp.Rgba[i + 2]);
        actual.R.Should().BeInRange(r - 2, r + 2, because);
        actual.G.Should().BeInRange(g - 2, g + 2, because);
        actual.B.Should().BeInRange(b - 2, b + 2, because);
    }

    private static string Blended(string mode, string childStyle = "")
        => $"<div style='height:60px;background:{Backdrop}'>"
            + $"<div style='width:40px;height:40px;background:{Source};mix-blend-mode:{mode};{childStyle}'></div></div>";

    [TestMethod]
    [Spec("compositing-1", "https://www.w3.org/TR/compositing-1/#blendingseparable")]
    [Spec("compositing-1", "https://www.w3.org/TR/compositing-1/#blendingnonseparable")]
    [DataRow("normal", 200, 100, 50)]
    [DataRow("multiply", 78, 59, 39)]
    [DataRow("screen", 222, 191, 211)]
    [DataRow("overlay", 157, 127, 167)]
    [DataRow("darken", 100, 100, 50)]
    [DataRow("lighten", 200, 150, 200)]
    [DataRow("color-dodge", 255, 247, 249)]
    [DataRow("color-burn", 57, 0, 0)]
    [DataRow("hard-light", 188, 118, 78)]
    [DataRow("soft-light", 134, 137, 174)]
    [DataRow("difference", 100, 50, 150)]
    [DataRow("exclusion", 143, 132, 172)]
    [DataRow("hue", 191, 124, 91)]
    [DataRow("saturation", 80, 155, 230)]
    [DataRow("color", 216, 116, 66)]
    [DataRow("luminosity", 84, 134, 184)]
    public void Mix_blend_mode_blends_with_the_parent_stacking_context(string mode, int r, int g, int b)
    {
        using var bmp = Paint(Blended(mode));

        ShouldBeNear(bmp, 20, 20, r, g, b, $"mix-blend-mode:{mode} blends the child with the parent's background");
        ShouldBeNear(bmp, 100, 20, 100, 150, 200, "the backdrop outside the child is unchanged");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void Plus_lighter_adds_premultiplied_colors()
    {
        using var bmp = Paint(Blended("plus-lighter"));

        ShouldBeNear(bmp, 20, 20, 255, 250, 250, "plus-lighter sums and clamps each channel");
    }

    [TestMethod]
    [Spec("compositing-1", "https://www.w3.org/TR/compositing-1/#generalformula")]
    [DataRow("multiply", 89, 104, 120)]
    [DataRow("difference", 100, 100, 175)]
    [DataRow("hue", 145, 137, 145)]
    public void A_translucent_source_blends_in_proportion_to_its_alpha(string mode, int r, int g, int b)
    {
        using var bmp = Paint(
            $"<div style='height:60px;background:{Backdrop}'>"
            + $"<div style='width:40px;height:40px;background:rgba(200,100,50,0.5);mix-blend-mode:{mode}'></div></div>");

        ShouldBeNear(bmp, 20, 20, r, g, b, "half the source blends and half the backdrop shows through");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void Opacity_applies_to_the_group_before_it_blends()
    {
        using var bmp = Paint(Blended("multiply", "opacity:0.5"));

        ShouldBeNear(bmp, 20, 20, 89, 104, 120, "the group fades to half and then multiplies");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void A_filter_applies_to_the_group_before_it_blends()
    {
        // invert(1) turns the source into rgb(55, 155, 205) before it multiplies.
        using var bmp = Paint(Blended("multiply", "filter:invert(1)"));

        ShouldBeNear(bmp, 20, 20, 22, 91, 161, "the inverted group multiplies with the backdrop");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void A_transformed_group_blends_where_it_is_drawn()
    {
        using var bmp = Paint(Blended("difference", "transform:translateX(100px)"));

        ShouldBeNear(bmp, 120, 20, 100, 50, 150, "the translated group blends at its new position");
        ShouldBeNear(bmp, 20, 20, 100, 150, 200, "nothing blends at the untransformed position");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void A_rotated_group_blends_only_where_it_covers()
    {
        using var bmp = Paint(Blended("difference", "margin-left:60px;margin-top:10px;transform:rotate(45deg)"));

        ShouldBeNear(bmp, 80, 30, 100, 50, 150, "the centre of the rotated square blends");
        ShouldBeNear(bmp, 61, 11, 100, 150, 200, "the corner the rotation uncovers keeps the backdrop");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void A_scrolled_viewport_at_device_scale_blends_in_place()
    {
        // The child covers page rows 40 to 80. Painting from page row 30 at
        // scale 2 puts it on device rows 20 to 100 and columns 0 to 80.
        using var bmp = Paint(
            $"<div style='height:100px;padding-top:40px;background:{Backdrop}'>"
            + $"<div style='width:40px;height:40px;background:{Source};mix-blend-mode:difference'></div></div>",
            new LayoutRect(0, 30, 200, 100), 2f);

        ShouldBeNear(bmp, 40, 60, 100, 50, 150, "the child blends at its device position");
        ShouldBeNear(bmp, 79, 99, 100, 50, 150, "the child's last device pixel blends");
        ShouldBeNear(bmp, 81, 60, 100, 150, 200, "the backdrop beside the child is unchanged");
        ShouldBeNear(bmp, 40, 101, 100, 150, 200, "the backdrop below the child is unchanged");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void The_whole_subtree_blends_as_one_group()
    {
        // The grandchild paints over the child inside the group, then the group
        // blends: the overlap shows the grandchild multiplied, never the child.
        using var bmp = Paint(
            $"<div style='height:60px;background:{Backdrop}'>"
            + "<div style='width:80px;height:40px;background:#fff;mix-blend-mode:multiply'>"
            + $"<div style='width:40px;height:40px;background:{Source}'></div></div></div>");

        ShouldBeNear(bmp, 20, 20, 78, 59, 39, "the grandchild multiplies with the backdrop");
        ShouldBeNear(bmp, 60, 20, 100, 150, 200, "white multiplies to the backdrop color");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void An_ancestor_overflow_clip_with_rounded_corners_crops_the_blended_result()
    {
        using var bmp = Paint(
            $"<div style='height:60px;background:{Backdrop}'>"
            + "<div style='width:40px;height:40px;overflow:hidden;border-radius:20px'>"
            + $"<div style='width:40px;height:40px;background:{Source};mix-blend-mode:difference'></div></div></div>");

        ShouldBeNear(bmp, 20, 20, 100, 50, 150, "the centre of the clip blends");
        ShouldBeNear(bmp, 1, 1, 100, 150, 200, "the rounded corner outside the clip keeps the backdrop");
    }

    [TestMethod]
    [Spec("compositing-1", IsolationUrl)]
    public void Isolation_isolate_hides_the_page_behind_the_isolated_parent()
    {
        // The isolated parent is transparent, so the blended child has no
        // backdrop inside its group and composites normally over the page.
        using var bmp = Paint(
            $"<div style='height:60px;background:{Backdrop}'>"
            + "<div style='isolation:isolate'>"
            + $"<div style='width:40px;height:40px;background:{Source};mix-blend-mode:multiply'></div></div></div>");

        ShouldBeNear(bmp, 20, 20, 200, 100, 50, "the child does not multiply with the page behind the isolated parent");
    }

    [TestMethod]
    [Spec("compositing-1", IsolationUrl)]
    public void A_blended_child_still_sees_its_isolated_parents_own_background()
    {
        using var bmp = Paint(
            "<div style='height:60px;background:#f00'>"
            + $"<div style='isolation:isolate;background:{Backdrop};height:50px'>"
            + $"<div style='width:40px;height:40px;background:{Source};mix-blend-mode:multiply'></div></div></div>");

        ShouldBeNear(bmp, 20, 20, 78, 59, 39, "the child multiplies with the isolated parent's background");
    }

    [TestMethod]
    [Spec("compositing-1", "https://www.w3.org/TR/compositing-1/#csscompositingrules_CSS")]
    [DataRow("position:relative;z-index:0")]
    [DataRow("transform:translateX(0)")]
    [DataRow("opacity:0.999")]
    [DataRow("clip-path:inset(0)")]
    public void Every_stacking_context_is_an_isolated_group(string parentStyle)
    {
        using var bmp = Paint(
            $"<div style='height:60px;background:{Backdrop}'>"
            + $"<div style='{parentStyle};height:50px'>"
            + $"<div style='width:40px;height:40px;background:{Source};mix-blend-mode:multiply'></div></div></div>");

        ShouldBeNear(bmp, 20, 20, 200, 100, 50, $"the stacking context ({parentStyle}) bounds the backdrop");
    }

    [TestMethod]
    [Spec("compositing-1", "https://www.w3.org/TR/compositing-1/#isolationblending")]
    public void The_root_group_blends_with_the_canvas()
    {
        using var bmp = Paint($"<div style='width:40px;height:40px;background:{Source};mix-blend-mode:difference'></div>");

        ShouldBeNear(bmp, 20, 20, 55, 155, 205, "difference against the white canvas inverts the source");
    }

    [TestMethod]
    [Spec("compositing-1", MixBlendModeUrl)]
    public void Normal_blending_paints_without_a_group()
    {
        var list = Build(
            "<div style='isolation:isolate;position:relative;z-index:1'>"
            + "<div style='width:40px;height:40px;background:#c86432;mix-blend-mode:normal;opacity:1'></div></div>");

        list.Items.Should().NotContain(item => item is PushBlendGroup, "normal blending needs no offscreen group");
    }
}
