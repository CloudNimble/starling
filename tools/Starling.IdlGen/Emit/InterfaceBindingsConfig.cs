// SPDX-License-Identifier: Apache-2.0
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starling.IdlGen.Emit;

/// <summary>An IDL interface and the C# type that implements it.</summary>
public sealed record InterfaceImplementation(string Name, string Implementation);

/// <summary>Members that the generator adds to an interface that a hand-written
/// installer defines.</summary>
public sealed record InterfaceExtension(string Interface, IReadOnlyList<string> Members);

/// <summary>The content of <c>Data/interface-bindings.json</c>. A member key is
/// "Interface.member".</summary>
public sealed record InterfaceBindingsConfig
{
    /// <summary>The namespaces of the implementation types and of their
    /// extension members.</summary>
    public required IReadOnlyList<string> Namespaces { get; init; }

    /// <summary>The interfaces that the generator defines in full. A parent
    /// comes before its children.</summary>
    public required IReadOnlyList<InterfaceImplementation> Interfaces { get; init; }

    /// <summary>Interfaces that a hand-written installer defines and that
    /// <c>DomWrappers</c> wraps. A generated member can take or return them.</summary>
    public required IReadOnlyList<InterfaceImplementation> EventTargets { get; init; }

    public required IReadOnlyList<InterfaceExtension> Extensions { get; init; }

    /// <summary>Interfaces whose constructor passes the associated Document of
    /// the global object as the first argument.</summary>
    public required IReadOnlyList<string> AssociatedDocumentConstructors { get; init; }

    /// <summary>Operations that a hand-written partial method binds, because it
    /// needs the realm or script values.</summary>
    public required IReadOnlyList<string> EscapeHatches { get; init; }

    /// <summary>Members that Starling does not expose.</summary>
    public required IReadOnlyList<string> NotImplemented { get; init; }

    public static string RepoPath(string repoRoot) =>
        Path.Combine(repoRoot, "tools", "Starling.IdlGen", "Data", "interface-bindings.json");

    public static InterfaceBindingsConfig Parse(string json) =>
        JsonSerializer.Deserialize(json, InterfaceBindingsConfigJson.Default.InterfaceBindingsConfig)
        ?? throw new InvalidOperationException("The interface bindings configuration is empty.");
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(InterfaceBindingsConfig))]
internal sealed partial class InterfaceBindingsConfigJson : JsonSerializerContext;
