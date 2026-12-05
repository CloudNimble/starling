// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

public enum TrustedTypeKind
{
    Html = 0,
    Script = 1,
    ScriptUrl = 2,
}

/// <summary>A string that a policy approved for one kind of injection sink. Its data never changes.</summary>
public abstract class TrustedValue(string data)
{
    public string Data { get; } = data;

    public override string ToString() => Data;

    public string Stringify() => Data;

    public string ToJSON() => Data;
}

public sealed class TrustedHtml(string data) : TrustedValue(data);

public sealed class TrustedScript(string data) : TrustedValue(data);

public sealed class TrustedScriptUrl(string data) : TrustedValue(data);

/// <summary>A policy callback. <paramref name="arguments"/> are the caller's extra
/// arguments, which the host passes through without reading. Null means the
/// empty string.</summary>
public delegate string? TrustedTypeCallback(string input, IReadOnlyList<object> arguments);

/// <summary>A named policy and the callbacks it was created with. A missing
/// callback means the policy cannot create that kind.</summary>
public sealed class TrustedTypePolicy
{
    private readonly IReadOnlyDictionary<TrustedTypeKind, TrustedTypeCallback> _callbacks;

    internal TrustedTypePolicy(string name, IReadOnlyDictionary<TrustedTypeKind, TrustedTypeCallback> callbacks)
    {
        Name = name;
        _callbacks = callbacks;
    }

    public string Name { get; }

    public bool CanCreate(TrustedTypeKind kind) => _callbacks.ContainsKey(kind);

    /// <summary>Trusted Types "create a Trusted Type". The callback for
    /// <paramref name="kind"/> must exist. Exceptions from the callback propagate.</summary>
    public TrustedValue Create(TrustedTypeKind kind, string input, IReadOnlyList<object> arguments)
    {
        var data = _callbacks[kind](input, arguments) ?? "";
        return kind switch
        {
            TrustedTypeKind.Html => new TrustedHtml(data),
            TrustedTypeKind.Script => new TrustedScript(data),
            TrustedTypeKind.ScriptUrl => new TrustedScriptUrl(data),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}

/// <summary>The <c>trustedTypes</c> object of one window. Starling parses no
/// Content Security Policy, so no <c>trusted-types</c> directive limits policy
/// creation and no sink requires a trusted value.</summary>
public sealed class TrustedTypePolicyFactory
{
    private const string HtmlNamespace = "http://www.w3.org/1999/xhtml";
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";
    private const string XLinkNamespace = "http://www.w3.org/1999/xlink";

    public TrustedHtml EmptyHtml { get; } = new("");

    public TrustedScript EmptyScript { get; } = new("");

    /// <summary>Null until a policy named "default" is created.</summary>
    public TrustedTypePolicy? DefaultPolicy { get; private set; }

    /// <summary>Trusted Types "create a Trusted Type policy". Returns null when
    /// <paramref name="name"/> is "default" and a default policy already exists.</summary>
    public TrustedTypePolicy? CreatePolicy(string name, IReadOnlyDictionary<TrustedTypeKind, TrustedTypeCallback> callbacks)
    {
        if (name == "default" && DefaultPolicy is not null)
        {
            return null;
        }

        var policy = new TrustedTypePolicy(name, callbacks);
        if (name == "default")
        {
            DefaultPolicy = policy;
        }

        return policy;
    }

    /// <summary>Trusted Types getAttributeType(). <paramref name="isEventHandler"/>
    /// reports whether a local name is an event handler content attribute of
    /// elements in the given namespace.</summary>
    public static TrustedTypeKind? AttributeType(string tagName, string attribute, string? elementNamespace, string? attributeNamespace,
        Func<string, string, bool> isEventHandler)
    {
        ArgumentNullException.ThrowIfNull(isEventHandler);
        var localName = tagName.ToLowerInvariantAscii();
        var name = attribute.ToLowerInvariantAscii();
        var elementNs = string.IsNullOrEmpty(elementNamespace) ? HtmlNamespace : elementNamespace;
        var attributeNs = attributeNamespace == "" ? null : attributeNamespace;
        if (attributeNs is null && (elementNs is HtmlNamespace or SvgNamespace or MathMlNamespace) && isEventHandler(elementNs, name))
        {
            return TrustedTypeKind.Script;
        }

        return (elementNs, localName, attributeNs, name) switch
        {
            (HtmlNamespace, "iframe", null, "srcdoc") => TrustedTypeKind.Html,
            (HtmlNamespace, "script", null, "src") => TrustedTypeKind.ScriptUrl,
            (SvgNamespace, "script", null or XLinkNamespace, "href") => TrustedTypeKind.ScriptUrl,
            _ => null,
        };
    }

    /// <summary>Trusted Types getPropertyType(). Property names are case-sensitive.</summary>
    public static TrustedTypeKind? PropertyType(string tagName, string property, string? elementNamespace)
    {
        var localName = tagName.ToLowerInvariantAscii();
        var elementNs = string.IsNullOrEmpty(elementNamespace) ? HtmlNamespace : elementNamespace;
        return (elementNs, localName, property) switch
        {
            (HtmlNamespace, "iframe", "srcdoc") => TrustedTypeKind.Html,
            (HtmlNamespace, "script", "innerText" or "text" or "textContent") => TrustedTypeKind.Script,
            (HtmlNamespace, "script", "src") => TrustedTypeKind.ScriptUrl,
            (_, _, "innerHTML" or "outerHTML") => TrustedTypeKind.Html,
            _ => null,
        };
    }
}

internal static class AsciiCase
{
    public static string ToLowerInvariantAscii(this string value) =>
        string.Create(value.Length, value, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                span[i] = c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
            }
        });
}
