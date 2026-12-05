// SPDX-License-Identifier: Apache-2.0
using System.Collections.Immutable;
using Starling.Net.Csp;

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

    public abstract TrustedTypeKind Kind { get; }

    public override string ToString() => Data;

    public string Stringify() => Data;

    public string ToJSON() => Data;
}

public sealed class TrustedHtml(string data) : TrustedValue(data)
{
    public override TrustedTypeKind Kind => TrustedTypeKind.Html;
}

public sealed class TrustedScript(string data) : TrustedValue(data)
{
    public override TrustedTypeKind Kind => TrustedTypeKind.Script;
}

public sealed class TrustedScriptUrl(string data) : TrustedValue(data)
{
    public override TrustedTypeKind Kind => TrustedTypeKind.ScriptUrl;
}

/// <summary>A policy callback. <paramref name="arguments"/> are the caller's
/// extra script values, which the host passes through without reading, or the
/// type name and sink name strings when a sink applies the default policy.
/// Null means the callback returned null or undefined.</summary>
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

    /// <summary>Trusted Types "get Trusted Type policy value" with
    /// throwIfMissing false, as "process value with a default policy" calls it.
    /// Null when the policy has no callback for <paramref name="kind"/> or the
    /// callback returns null or undefined.</summary>
    internal string? ApplyAsDefault(TrustedTypeKind kind, string input, string sink) =>
        _callbacks.TryGetValue(kind, out var callback) ? callback(input, [TrustedTypeSinkTable.TypeName(kind), sink]) : null;
}

/// <summary>An injection sink: the trusted type it requires and its name in
/// violation reports and default-policy calls.</summary>
/// <param name="Kind">The required trusted type.</param>
/// <param name="Name">The sink name, such as <c>HTMLIFrameElement srcdoc</c>.</param>
public readonly record struct TrustedSink(TrustedTypeKind Kind, string Name);

/// <summary>
/// The element attributes and properties that are injection sinks. Both
/// <c>getAttributeType()</c>, <c>getPropertyType()</c> and the sink checks read
/// these tables, so what script is told always matches what is enforced.
/// </summary>
public static class TrustedTypeSinkTable
{
    public const string HtmlNamespace = "http://www.w3.org/1999/xhtml";
    public const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";
    private const string XLinkNamespace = "http://www.w3.org/1999/xlink";

    /// <summary>The interface name of a trusted type.</summary>
    public static string TypeName(TrustedTypeKind kind) => kind switch
    {
        TrustedTypeKind.Html => "TrustedHTML",
        TrustedTypeKind.Script => "TrustedScript",
        _ => "TrustedScriptURL",
    };

    /// <summary>Trusted Types §2.3.2 getAttributeType(): names fold to ASCII
    /// lowercase, an empty or null element namespace means HTML, and an empty
    /// attribute namespace means none.</summary>
    public static TrustedTypeKind? AttributeType(string tagName, string attribute, string? elementNamespace, string? attributeNamespace,
        Func<string, string, bool> isEventHandler) =>
        ForAttribute(tagName.AsciiLowercase(), attribute.AsciiLowercase(),
            string.IsNullOrEmpty(elementNamespace) ? HtmlNamespace : elementNamespace, attributeNamespace, isEventHandler)?.Kind;

    /// <summary>Trusted Types §2.3.2 getPropertyType(): the tag name folds to
    /// ASCII lowercase and an empty or null element namespace means HTML.</summary>
    public static TrustedTypeKind? PropertyType(string tagName, string property, string? elementNamespace) =>
        ForProperty(tagName.AsciiLowercase(), property, string.IsNullOrEmpty(elementNamespace) ? HtmlNamespace : elementNamespace)?.Kind;

    /// <summary>Trusted Types "get Trusted Type data for attribute". Names
    /// match exactly. <paramref name="isEventHandler"/> reports whether a local
    /// name is an event handler content attribute of elements in the given namespace.</summary>
    /// <param name="localName">The element's local name.</param>
    /// <param name="attribute">The attribute's local name.</param>
    /// <param name="elementNamespace">The element's namespace. Empty means none.</param>
    /// <param name="attributeNamespace">The attribute's namespace. Null or empty means none.</param>
    /// <param name="isEventHandler">Whether a name is an event handler content attribute.</param>
    public static TrustedSink? ForAttribute(string localName, string attribute, string elementNamespace, string? attributeNamespace,
        Func<string, string, bool> isEventHandler)
    {
        ArgumentNullException.ThrowIfNull(elementNamespace);
        ArgumentNullException.ThrowIfNull(isEventHandler);
        var elementNs = elementNamespace;
        var attributeNs = string.IsNullOrEmpty(attributeNamespace) ? null : attributeNamespace;
        if (attributeNs is null && attribute.StartsWith("on", StringComparison.Ordinal)
            && (elementNs is HtmlNamespace or SvgNamespace or MathMlNamespace) && isEventHandler(elementNs, attribute))
        {
            return new TrustedSink(TrustedTypeKind.Script, "Element " + attribute);
        }

        return (elementNs, localName, attributeNs, attribute) switch
        {
            (HtmlNamespace, "iframe", null, "srcdoc") => new TrustedSink(TrustedTypeKind.Html, "HTMLIFrameElement srcdoc"),
            (HtmlNamespace, "script", null, "src") => new TrustedSink(TrustedTypeKind.ScriptUrl, "HTMLScriptElement src"),
            (SvgNamespace, "script", null or XLinkNamespace, "href") => new TrustedSink(TrustedTypeKind.ScriptUrl, "SVGScriptElement href"),
            _ => null,
        };
    }

    /// <summary>The sink of an element property. Property names are case-sensitive.</summary>
    /// <param name="localName">The element's local name.</param>
    /// <param name="property">The property name.</param>
    /// <param name="elementNamespace">The element's namespace. Empty means none.</param>
    public static TrustedSink? ForProperty(string localName, string property, string elementNamespace)
    {
        ArgumentNullException.ThrowIfNull(elementNamespace);
        return (elementNamespace, localName, property) switch
        {
            (HtmlNamespace, "iframe", "srcdoc") => new TrustedSink(TrustedTypeKind.Html, "HTMLIFrameElement srcdoc"),
            (HtmlNamespace, "script", "innerText") => new TrustedSink(TrustedTypeKind.Script, "HTMLScriptElement innerText"),
            (HtmlNamespace, "script", "text") => new TrustedSink(TrustedTypeKind.Script, "HTMLScriptElement text"),
            (HtmlNamespace, "script", "textContent") => new TrustedSink(TrustedTypeKind.Script, "HTMLScriptElement textContent"),
            (HtmlNamespace, "script", "src") => new TrustedSink(TrustedTypeKind.ScriptUrl, "HTMLScriptElement src"),
            (_, _, "innerHTML") => new TrustedSink(TrustedTypeKind.Html, "Element innerHTML"),
            (_, _, "outerHTML") => new TrustedSink(TrustedTypeKind.Html, "Element outerHTML"),
            _ => null,
        };
    }
}

/// <summary>
/// The <c>trustedTypes</c> object of one global, and the Trusted Types checks
/// of its sinks. Policies come from the global's CSP list; violations go to the
/// global's reporter.
/// </summary>
public sealed class TrustedTypePolicyFactory
{
    private readonly Func<CspList> _policies;
    private readonly Action<ImmutableArray<CspViolation>> _report;

    // A default policy whose callback writes to a sink would otherwise call
    // itself without end; a nested sink check runs as if there were no default policy.
    private bool _applyingDefaultPolicy;

    // The global's "created policy names", for the trusted-types directive.
    private readonly HashSet<string> _createdPolicyNames = new(StringComparer.Ordinal);

    /// <summary>The <c>trustedTypes</c> object of a global with the given policies.</summary>
    /// <param name="policies">The global's current CSP list.</param>
    /// <param name="report">Reports violations for the global.</param>
    public TrustedTypePolicyFactory(Func<CspList> policies, Action<ImmutableArray<CspViolation>> report)
    {
        ArgumentNullException.ThrowIfNull(policies);
        ArgumentNullException.ThrowIfNull(report);
        _policies = policies;
        _report = report;
    }

    public TrustedHtml EmptyHtml { get; } = new("");

    public TrustedScript EmptyScript { get; } = new("");

    /// <summary>Null until a policy named "default" is created.</summary>
    public TrustedTypePolicy? DefaultPolicy { get; private set; }

    /// <summary>Trusted Types "create a Trusted Type policy": checks the name
    /// against the <c>trusted-types</c> directives, reporting any violation,
    /// then creates the policy unless it would be a second default policy.</summary>
    public TrustedTypePolicyCreation CreatePolicy(string name, IReadOnlyDictionary<TrustedTypeKind, TrustedTypeCallback> callbacks)
    {
        ArgumentNullException.ThrowIfNull(name);
        var verdict = _policies().CheckTrustedTypePolicy(name, _createdPolicyNames);
        _report(verdict.Violations);
        if (verdict.Blocked)
        {
            return new TrustedTypePolicyCreation.BlockedByCsp();
        }

        if (name == "default" && DefaultPolicy is not null)
        {
            return new TrustedTypePolicyCreation.DuplicateDefault();
        }

        var policy = new TrustedTypePolicy(name, callbacks);
        if (name == "default")
        {
            DefaultPolicy = policy;
        }

        _createdPolicyNames.Add(name);
        return new TrustedTypePolicyCreation.Created(policy);
    }

    /// <summary>Whether a policy of the global requires Trusted Types for its
    /// <c>'script'</c> sinks.</summary>
    /// <param name="includeReportOnly">Whether a report-only policy counts.</param>
    public bool RequiresTrustedTypes(bool includeReportOnly) => _policies().RequiresTrustedTypes(includeReportOnly);

    /// <summary>Trusted Types §4.1.3 "get Trusted Type compliant string" for
    /// an input that is not of the <paramref name="expected"/> type. Returns the
    /// input unchanged when no policy requires Trusted Types, else the default
    /// policy's result. Null means an enforced policy refuses the input, after
    /// its violation is reported. Exceptions from the default policy propagate.</summary>
    /// <param name="expected">The trusted type the sink requires.</param>
    /// <param name="input">The string the sink received.</param>
    /// <param name="sink">The sink name, such as <c>Element innerHTML</c>.</param>
    public string? CompliantString(TrustedTypeKind expected, string input, string sink)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(sink);
        var policies = _policies();
        if (!policies.RequiresTrustedTypes(includeReportOnly: true))
        {
            return input;
        }

        if (ApplyDefaultPolicy(expected, input, sink) is { } converted)
        {
            return converted;
        }

        return MismatchedString(input, sink);
    }

    /// <summary>Trusted Types "should sink type mismatch violation be blocked
    /// by Content Security Policy?" for an input no policy converted: reports
    /// the violation, then gives null when an enforced policy blocks the input,
    /// else the input.</summary>
    /// <param name="input">The string the sink received.</param>
    /// <param name="sink">The sink name, such as <c>Location href</c>.</param>
    public string? MismatchedString(string input, string sink)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(sink);
        var verdict = _policies().CheckTrustedTypesSink(sink, input);
        _report(verdict.Violations);
        return verdict.Blocked ? null : input;
    }

    /// <summary>Trusted Types "process value with a default policy": the
    /// default policy's data for <paramref name="input"/>, or null without a
    /// default policy, without a callback for the type, or when the callback
    /// returns null or undefined.</summary>
    private string? ApplyDefaultPolicy(TrustedTypeKind expected, string input, string sink)
    {
        if (DefaultPolicy is not { } policy || _applyingDefaultPolicy)
        {
            return null;
        }

        _applyingDefaultPolicy = true;
        try
        {
            return policy.ApplyAsDefault(expected, input, sink);
        }
        finally
        {
            _applyingDefaultPolicy = false;
        }
    }
}

/// <summary>The outcome of <c>createPolicy</c>.</summary>
public abstract record TrustedTypePolicyCreation
{
    private TrustedTypePolicyCreation()
    {
    }

    /// <summary>The new policy.</summary>
    public sealed record Created(TrustedTypePolicy Policy) : TrustedTypePolicyCreation;

    /// <summary>An enforced <c>trusted-types</c> directive does not allow the name.</summary>
    public sealed record BlockedByCsp : TrustedTypePolicyCreation;

    /// <summary>The name is <c>default</c> and the global has a default policy.</summary>
    public sealed record DuplicateDefault : TrustedTypePolicyCreation;
}
