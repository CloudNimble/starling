// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using System.Text;

namespace Starling.Dom.XPath;

/// <summary>A core library function and its accepted argument counts. <see cref="MaxArguments"/> is
/// null for a function with a variable number of trailing arguments.</summary>
internal sealed record XPathFunction(int MinArguments, int? MaxArguments, Func<XPathContext, XPathExpr[], XPathValue> Invoke)
{
    public bool Accepts(int count) => count >= MinArguments && (MaxArguments is not { } max || count <= max);
}

/// <summary>XPath 1.0 §4 core function library. String positions count characters (Unicode code
/// points), not UTF-16 code units.</summary>
internal static class XPathFunctions
{
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    public static readonly FrozenDictionary<string, XPathFunction> Library = new Dictionary<string, XPathFunction>(StringComparer.Ordinal)
    {
        // §4.1 node-set functions.
        ["last"] = new(0, 0, static (context, _) => new XPathNumber(context.Size)),
        ["position"] = new(0, 0, static (context, _) => new XPathNumber(context.Position)),
        ["count"] = new(1, 1, static (context, args) => new XPathNumber(args[0].EvaluateNodeSet(context).Count)),
        ["id"] = new(1, 1, Id),
        ["local-name"] = new(0, 1, static (context, args) => new XPathString(FirstNode(context, args) is { } node ? LocalName(node) : "")),
        ["namespace-uri"] = new(0, 1, static (context, args) => new XPathString(FirstNode(context, args) is { } node ? NamespaceUri(node) : "")),
        ["name"] = new(0, 1, static (context, args) => new XPathString(FirstNode(context, args) is { } node ? QualifiedName(node) : "")),

        // §4.2 string functions.
        ["string"] = new(0, 1, static (context, args) => new XPathString(StringArgument(context, args))),
        ["concat"] = new(2, null, Concat),
        ["starts-with"] = new(2, 2, static (context, args) =>
            XPathBoolean.Of(String(context, args[0]).StartsWith(String(context, args[1]), StringComparison.Ordinal))),
        ["contains"] = new(2, 2, static (context, args) =>
            XPathBoolean.Of(String(context, args[0]).Contains(String(context, args[1]), StringComparison.Ordinal))),
        ["substring-before"] = new(2, 2, SubstringBefore),
        ["substring-after"] = new(2, 2, SubstringAfter),
        ["substring"] = new(2, 3, Substring),
        ["string-length"] = new(0, 1, static (context, args) => new XPathNumber(CodePoints(StringArgument(context, args)).Count)),
        ["normalize-space"] = new(0, 1, static (context, args) => new XPathString(NormalizeSpace(StringArgument(context, args)))),
        ["translate"] = new(3, 3, Translate),

        // §4.3 boolean functions.
        ["boolean"] = new(1, 1, static (context, args) => XPathBoolean.Of(args[0].Evaluate(context).ToBoolean())),
        ["not"] = new(1, 1, static (context, args) => XPathBoolean.Of(!args[0].Evaluate(context).ToBoolean())),
        ["true"] = new(0, 0, static (_, _) => XPathBoolean.True),
        ["false"] = new(0, 0, static (_, _) => XPathBoolean.False),
        ["lang"] = new(1, 1, Lang),

        // §4.4 number functions.
        ["number"] = new(0, 1, static (context, args) => new XPathNumber(args.Length == 0
            ? XPathNumber.Parse(XPathTree.StringValue(context.Node))
            : args[0].Evaluate(context).ToNumber())),
        ["sum"] = new(1, 1, Sum),
        ["floor"] = new(1, 1, static (context, args) => new XPathNumber(Math.Floor(Number(context, args[0])))),
        ["ceiling"] = new(1, 1, static (context, args) => new XPathNumber(Math.Ceiling(Number(context, args[0])))),
        ["round"] = new(1, 1, static (context, args) => new XPathNumber(Round(Number(context, args[0])))),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static string String(XPathContext context, XPathExpr expr) => expr.Evaluate(context).ToStringValue();

    private static double Number(XPathContext context, XPathExpr expr) => expr.Evaluate(context).ToNumber();

    private static string StringArgument(XPathContext context, XPathExpr[] args) =>
        args.Length == 0 ? XPathTree.StringValue(context.Node) : String(context, args[0]);

    // An omitted argument defaults to a node-set with the context node as its only member.
    private static Node? FirstNode(XPathContext context, XPathExpr[] args)
    {
        if (args.Length == 0)
        {
            return context.Node;
        }

        var nodes = args[0].EvaluateNodeSet(context);
        return nodes.Count == 0 ? null : nodes[0];
    }

    private static string LocalName(Node node) => node switch
    {
        Element element => element.LocalName,
        AttrNode attr => attr.LocalName,
        ProcessingInstruction instruction => instruction.Target,
        _ => "",
    };

    private static string NamespaceUri(Node node) => node switch
    {
        Element element => element.Namespace,
        AttrNode attr => attr.Namespace ?? "",
        _ => "",
    };

    private static string QualifiedName(Node node)
    {
        string? prefix = node switch
        {
            Element element => element.Prefix,
            AttrNode attr => attr.Prefix,
            _ => null,
        };
        return string.IsNullOrEmpty(prefix) ? LocalName(node) : prefix + ":" + LocalName(node);
    }

    // §4.1 id(): a node-set argument contributes the string-value of each node. Any other argument
    // is converted to a string. Each whitespace-separated token names an element by its ID.
    private static XPathNodeSet Id(XPathContext context, XPathExpr[] args)
    {
        var argument = args[0].Evaluate(context);
        var tokens = new List<string>();
        if (argument is XPathNodeSet set)
        {
            foreach (var node in set.Nodes)
            {
                tokens.AddRange(SplitWhitespace(XPathTree.StringValue(node)));
            }
        }
        else
        {
            tokens.AddRange(SplitWhitespace(argument.ToStringValue()));
        }

        if (tokens.Count == 0)
        {
            return XPathNodeSet.Empty;
        }

        var wanted = new HashSet<string>(tokens, StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Node>();
        var root = XPathTree.Root(context.Node);
        foreach (var node in XPathTree.Axis(XPathAxis.DescendantOrSelf, root))
        {
            if (node is Element element && element.GetAttributeNS(null, "id") is { Length: > 0 } id
                && wanted.Contains(id) && found.Add(id))
            {
                result.Add(element);
                if (found.Count == wanted.Count)
                {
                    break;
                }
            }
        }

        return new XPathNodeSet(result);
    }

    private static IEnumerable<string> SplitWhitespace(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && XPathLexer.IsWhitespace(text[i]))
            {
                i++;
            }

            int start = i;
            while (i < text.Length && !XPathLexer.IsWhitespace(text[i]))
            {
                i++;
            }

            if (i > start)
            {
                yield return text[start..i];
            }
        }
    }

    private static XPathString Concat(XPathContext context, XPathExpr[] args)
    {
        var builder = new StringBuilder();
        foreach (var arg in args)
        {
            builder.Append(String(context, arg));
        }

        return new XPathString(builder.ToString());
    }

    private static XPathString SubstringBefore(XPathContext context, XPathExpr[] args)
    {
        var text = String(context, args[0]);
        int index = text.IndexOf(String(context, args[1]), StringComparison.Ordinal);
        return new XPathString(index < 0 ? "" : text[..index]);
    }

    private static XPathString SubstringAfter(XPathContext context, XPathExpr[] args)
    {
        var text = String(context, args[0]);
        var search = String(context, args[1]);
        int index = text.IndexOf(search, StringComparison.Ordinal);
        return new XPathString(index < 0 ? "" : text[(index + search.Length)..]);
    }

    // §4.2 substring(): keeps each character whose position p satisfies p >= round(start) and,
    // with a length, p < round(start) + round(length). NaN and infinities follow IEEE 754.
    private static XPathString Substring(XPathContext context, XPathExpr[] args)
    {
        var characters = CodePoints(String(context, args[0]));
        double start = Round(Number(context, args[1]));
        double end = args.Length == 3 ? start + Round(Number(context, args[2])) : double.PositiveInfinity;
        var builder = new StringBuilder();
        for (int i = 0; i < characters.Count; i++)
        {
            double position = i + 1;
            if (position >= start && position < end)
            {
                builder.Append(characters[i]);
            }
        }

        return new XPathString(builder.ToString());
    }

    private static string NormalizeSpace(string text) => string.Join(' ', SplitWhitespace(text));

    private static XPathString Translate(XPathContext context, XPathExpr[] args)
    {
        var text = CodePoints(String(context, args[0]));
        var from = CodePoints(String(context, args[1]));
        var to = CodePoints(String(context, args[2]));
        var builder = new StringBuilder();
        foreach (var character in text)
        {
            int index = from.IndexOf(character);
            if (index < 0)
            {
                builder.Append(character);
            }
            else if (index < to.Count)
            {
                builder.Append(to[index]);
            }
        }

        return new XPathString(builder.ToString());
    }

    // §4.3 lang(): the nearest xml:lang attribute on the context node or an ancestor matches the
    // argument case-insensitively, either exactly or up to a '-' suffix.
    private static XPathBoolean Lang(XPathContext context, XPathExpr[] args)
    {
        var wanted = String(context, args[0]);
        for (Node? node = context.Node; node is not null; node = XPathTree.Parent(node))
        {
            if (node is Element element && element.GetAttributeNS(XmlNamespace, "lang") is { } lang)
            {
                bool matches = lang.Length >= wanted.Length
                    && lang.AsSpan(0, wanted.Length).Equals(wanted, StringComparison.OrdinalIgnoreCase)
                    && (lang.Length == wanted.Length || lang[wanted.Length] == '-');
                return XPathBoolean.Of(matches);
            }
        }

        return XPathBoolean.False;
    }

    private static XPathNumber Sum(XPathContext context, XPathExpr[] args)
    {
        double total = 0;
        foreach (var node in args[0].EvaluateNodeSet(context))
        {
            total += XPathNumber.Parse(XPathTree.StringValue(node));
        }

        return new XPathNumber(total);
    }

    /// <summary>§4.4 round(): the closest integer, ties toward positive infinity. NaN, infinities
    /// and negative zero are returned unchanged, and values in [-0.5, 0) give negative zero.</summary>
    public static double Round(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0)
        {
            return value;
        }

        if (value is < 0 and >= -0.5)
        {
            return -0.0;
        }

        double floor = Math.Floor(value);
        return value - floor >= 0.5 ? floor + 1 : floor;
    }

    private static List<string> CodePoints(string text)
    {
        var characters = new List<string>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                characters.Add(text.Substring(i, 2));
                i++;
            }
            else
            {
                characters.Add(text[i].ToString());
            }
        }

        return characters;
    }
}
