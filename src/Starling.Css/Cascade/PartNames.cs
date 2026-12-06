// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Cascade;

/// <summary>The part names CSS Shadow 1 §5 gives an element through its
/// <c>part</c> attribute and the <c>exportparts</c> attributes of the hosts
/// around it.</summary>
internal static class PartNames
{
    private static readonly char[] s_whitespace = [' ', '\t', '\n', '\f', '\r'];

    /// <summary>The tokens of a <c>part</c> attribute.</summary>
    public static HashSet<string> Parse(string part)
        => new(part.Split(s_whitespace, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    /// <summary>The names a host's tree knows the parts of its shadow tree
    /// by: each mapping of <paramref name="exportparts"/>, <c>name</c> or
    /// <c>inner:outer</c>, whose inner name is in <paramref name="inner"/>.
    /// A mapping that is not one or two identifiers is skipped.</summary>
    public static HashSet<string> Export(string? exportparts, HashSet<string> inner)
    {
        var outer = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(exportparts))
        {
            return outer;
        }

        foreach (var mapping in exportparts.Split(','))
        {
            var colon = mapping.IndexOf(':', StringComparison.Ordinal);
            var from = (colon < 0 ? mapping : mapping[..colon]).Trim(s_whitespace);
            var to = (colon < 0 ? mapping : mapping[(colon + 1)..]).Trim(s_whitespace);
            if (IsName(from) && IsName(to) && inner.Contains(from))
            {
                outer.Add(to);
            }
        }

        return outer;
    }

    private static bool IsName(string name) => name.Length > 0 && name.IndexOfAny([.. s_whitespace, ':']) < 0;
}
