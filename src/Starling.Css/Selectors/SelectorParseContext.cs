// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;

namespace Starling.Css.Selectors;

/// <summary>What the rules around a selector declare that its parse needs.</summary>
public sealed record SelectorParseContext
{
    public static SelectorParseContext Default { get; } = new();

    /// <summary>A context for the rules of a sheet that declares no namespace.</summary>
    public static SelectorParseContext NoNamespaces { get; } = new() { Namespaces = FrozenDictionary<string, string>.Empty };

    /// <summary>CSS Namespaces 3 §3: each prefix a sheet's <c>@namespace</c>
    /// rules declare, mapped to its namespace URI. The empty key holds the
    /// default namespace. Null when the declarations are not known, where any
    /// prefix parses and matches every namespace.</summary>
    public IReadOnlyDictionary<string, string>? Namespaces { get; init; }

    /// <summary>What <c>&amp;</c> stands for: the parent selectors inside a
    /// nested style rule, <c>:where(:scope)</c> inside <c>@scope</c>; null
    /// where <c>&amp;</c> is not a selector.</summary>
    public SimpleSelector? Nesting { get; init; }

    /// <summary>CSS Cascade 6 §2.5: whether an explicit <c>:scope</c>, like
    /// <c>&amp;</c>, keeps a relative selector from taking
    /// <see cref="Nesting"/> as its implied start, as in the style rules
    /// directly inside <c>@scope</c>.</summary>
    public bool ScopeAnchors { get; init; }
}
