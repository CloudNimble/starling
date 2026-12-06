// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;

namespace Starling.Css.PropertiesValues;

/// <summary>
/// The custom properties that script registered for one document with
/// <c>CSS.registerProperty</c> (CSS Properties and Values API 1 §3). The
/// document's style engines read it, and a registration here takes precedence
/// over an <c>@property</c> rule of the same name.
/// </summary>
public sealed class CustomPropertyRegistry
{
    private static readonly ConditionalWeakTable<Document, CustomPropertyRegistry> s_documents = new();

    private readonly Dictionary<string, RegisteredProperty> _registered = new(StringComparer.Ordinal);
    private readonly Document? _document;

    /// <summary>A registry with no document, for a style engine used alone.</summary>
    public CustomPropertyRegistry()
    {
    }

    private CustomPropertyRegistry(Document document)
    {
        _document = document;
    }

    /// <summary>The registry of <paramref name="document"/>, shared by its
    /// script realm and its style engines.</summary>
    public static CustomPropertyRegistry For(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return s_documents.GetValue(document, static d => new CustomPropertyRegistry(d));
    }

    /// <summary>Changes each time a registration succeeds.</summary>
    public int Version { get; private set; }

    /// <summary>The registrations, keyed by name with its leading <c>--</c>.</summary>
    public IReadOnlyDictionary<string, RegisteredProperty> Registered => _registered;

    /// <summary>
    /// Runs the <c>registerProperty</c> steps of §3.1. On success the document
    /// restyles. <paramref name="initialValue"/> is null when the descriptor
    /// has none.
    /// </summary>
    public RegistrationOutcome Register(string name, string syntax, bool inherits, string? initialValue)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(syntax);
        if (!name.StartsWith("--", StringComparison.Ordinal))
        {
            return RegistrationOutcome.InvalidSyntax;
        }

        if (_registered.ContainsKey(name))
        {
            return RegistrationOutcome.AlreadyRegistered;
        }

        var property = new RegisteredProperty(name, syntax, inherits, initialValue);
        if (CustomPropertyRegistration.TryCreate(property) is null)
        {
            return RegistrationOutcome.InvalidSyntax;
        }

        _registered.Add(name, property);
        Version++;
        _document?.NotifyStyleSheetsChanged();
        return RegistrationOutcome.Registered;
    }
}

/// <summary>The result of <see cref="CustomPropertyRegistry.Register"/>.</summary>
public enum RegistrationOutcome
{
    Unknown = 0,

    Registered,

    /// <summary>The name, syntax or initial value is invalid: a
    /// <c>SyntaxError</c>.</summary>
    InvalidSyntax,

    /// <summary>Script already registered the name: an
    /// <c>InvalidModificationError</c>.</summary>
    AlreadyRegistered,
}
