// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Css.Media;
using Starling.Dom;
using Starling.Html;
using Starling.Layout.Incremental;
using Starling.Layout.Tree;

namespace Starling.Paint.Tests;

/// <summary>
/// A script layout after a change to the rules a new style engine would add
/// gives the boxes those rules give.
/// </summary>
[TestClass]
public sealed class ScriptLayoutStyleTests
{
    private static readonly Starling.Layout.Size Viewport = new(800, 600);

    private static (Starling.Layout.Box.BlockBox Root, LayoutSession Session) Layout(
        Painter painter, LayoutSession? session, Document document, ColorScheme scheme, double resolution)
    {
        var (root, _, next) = painter.LayoutDocumentForScript(
            session, document, Viewport, defaultFontSize: null, NullImageResolver.Instance, externalStylesheet: null,
            webFonts: null, scheme, resolution, scrollState: null, CancellationToken.None);
        return (root, next);
    }

    [TestMethod]
    public void Color_scheme_change_applies_its_media_rules()
    {
        var document = HtmlParser.Parse(
            "<style>#k { height: 10px; } @media (prefers-color-scheme: dark) { #k { height: 30px; } }</style><div id=k></div>");
        var painter = new Painter();
        var (_, session) = Layout(painter, session: null, document, ColorScheme.Light, resolution: 1);

        var (root, _) = Layout(painter, session, document, ColorScheme.Dark, resolution: 1);

        ById(root, "k").Frame.Height.Should().Be(30);
    }

    [TestMethod]
    public void Resolution_change_applies_its_media_rules()
    {
        var document = HtmlParser.Parse(
            "<style>#k { height: 10px; } @media (min-resolution: 2dppx) { #k { height: 30px; } }</style><div id=k></div>");
        var painter = new Painter();
        var (_, session) = Layout(painter, session: null, document, ColorScheme.Light, resolution: 1);

        var (root, _) = Layout(painter, session, document, ColorScheme.Light, resolution: 2);

        ById(root, "k").Frame.Height.Should().Be(30);
    }

    [TestMethod]
    public void Shadow_style_change_applies_its_rules()
    {
        var document = HtmlParser.Parse("<div id=host></div>");
        var shadow = document.GetElementById("host")!.AttachShadow(new ShadowRootInit
        {
            Mode = ShadowRootMode.Open,
            DelegatesFocus = false,
            SlotAssignment = SlotAssignmentMode.Named,
            Clonable = false,
            Serializable = false,
        });
        shadow.InnerHTML = "<style>#k { display: block; height: 10px; }</style><span id=k></span>";
        var painter = new Painter();
        var (_, session) = Layout(painter, session: null, document, ColorScheme.Light, resolution: 1);

        shadow.FirstChild!.TextContent = "#k { display: block; height: 30px; }";
        var (root, _) = Layout(painter, session, document, ColorScheme.Light, resolution: 1);

        ById(root, "k").Frame.Height.Should().Be(30);
    }

    private static Starling.Layout.Box.Box ById(Starling.Layout.Box.Box root, string id)
        => TryById(root, id) ?? throw new InvalidOperationException($"no box for #{id}");

    private static Starling.Layout.Box.Box? TryById(Starling.Layout.Box.Box box, string id)
    {
        if (box.Element?.GetAttribute("id") == id)
        {
            return box;
        }

        foreach (var child in box.Children)
        {
            if (TryById(child, id) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }
}
