// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;
using Starling.Js.Runtime;

namespace Starling.Bindings;

/// <summary>
/// HTML §7.1.5 sandboxing: the decisions that read a document's active
/// sandboxing flag set. <see cref="Document.ApplySandboxingFlags"/> sets the
/// flags, and with them the document's opaque origin, while the document is
/// created.
/// </summary>
internal static class DocumentSandboxing
{
    /// <summary>HTML "scripting is disabled" for a window whose document is
    /// <paramref name="document"/>: its sandbox blocks scripts.</summary>
    public static bool ScriptingDisabled(Document document) => document.ActiveSandboxingFlags.Has(SandboxingFlag.Scripts);

    /// <summary>HTML "determine the creation sandboxing flags" for a document that
    /// <paramref name="frame"/> is about to show: the flags of its <c>sandbox</c>
    /// attribute, now, and those of the document that contains the frame.</summary>
    public static SandboxingFlagSet CreationFlags(Element frame)
    {
        var own = frame is { Namespace: Element.HtmlNamespace, LocalName: "iframe" } && frame.GetAttribute("sandbox") is { } directive
            ? SandboxingFlagSet.Parse(directive)
            : SandboxingFlagSet.None;
        return frame.OwnerDocument is { } container ? own.Union(container.ActiveSandboxingFlags) : own;
    }

    /// <summary>HTML "allowed by sandboxing to navigate": whether script of the window
    /// <paramref name="source"/> may navigate the window <paramref name="target"/>.</summary>
    public static bool AllowedToNavigate(JsRealm source, JsRealm target)
    {
        if (ReferenceEquals(source, target) || IsAncestor(source, target))
        {
            return true;
        }

        // The top-level window has its own flags. Any other window, a parent that is not the
        // top-level one included, is closed to a sandboxed source.
        var flags = WindowBinding.AssociatedDocument(source).ActiveSandboxingFlags;
        if (IFrameBinding.ParentWindow(target) is null)
        {
            return !flags.Has(WindowBinding.HasTransientActivation(source)
                ? SandboxingFlag.TopLevelNavigationWithUserActivation
                : SandboxingFlag.TopLevelNavigationWithoutUserActivation);
        }

        return !flags.Has(SandboxingFlag.Navigation);
    }

    // A frame inserted into its own document makes a cycle; the depth cap bounds the walk.
    private static bool IsAncestor(JsRealm ancestor, JsRealm realm)
    {
        var current = realm;
        for (var steps = 0; steps <= IFrameBinding.MaxFrameDepth; steps++)
        {
            if (IFrameBinding.ParentWindow(current) is not { } parent)
            {
                return false;
            }

            if (ReferenceEquals(parent, ancestor))
            {
                return true;
            }

            current = parent;
        }

        return false;
    }
}
