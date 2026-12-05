// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;

namespace Starling.Dom;

/// <summary>The supported tokens of the HTML attributes that DOMTokenList
/// reflects: the keywords whose processing Starling implements.</summary>
internal static class HtmlSupportedTokens
{
    // HTML §4.6.7: the link types Starling processes on link elements.
    private static readonly FrozenSet<string> LinkRel = new[] { "modulepreload", "preload", "stylesheet" }.ToFrozenSet(StringComparer.Ordinal);

    // HTML §2.5.8: the blocking attribute's supported tokens are the possible
    // blocking tokens, whether or not the user agent blocks rendering.
    private static readonly FrozenSet<string> Blocking = new[] { "render" }.ToFrozenSet(StringComparer.Ordinal);

    // noopener, noreferrer and opener on a, area and form count only when the
    // user agent supports them. Starling processes none.
    private static readonly FrozenSet<string> None = FrozenSet<string>.Empty;

    // HTML §4.8.5: the sandbox keywords whose restrictions Starling enforces. The
    // popup, download, modal, pointer lock, orientation lock and presentation
    // keywords lift restrictions on features Starling does not have.
    private static readonly FrozenSet<string> Sandbox = new[]
    {
        "allow-forms", "allow-same-origin", "allow-scripts", "allow-top-navigation", "allow-top-navigation-by-user-activation",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The supported tokens of <paramref name="attributeName"/> on
    /// <paramref name="element"/>, or null when the attribute defines none.</summary>
    public static IReadOnlySet<string>? For(Element element, string attributeName)
    {
        if (element.Namespace != Element.HtmlNamespace)
        {
            return null;
        }

        return (element.LocalName, attributeName) switch
        {
            ("link", "rel") => LinkRel,
            ("a" or "area" or "form", "rel") => None,
            ("iframe", "sandbox") => Sandbox,
            ("link" or "script" or "style", "blocking") => Blocking,
            _ => null,
        };
    }
}
