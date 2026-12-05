// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Runtime;

/// <summary>What HostEnsureCanCompileStrings is asked to allow.</summary>
public enum StringCompilationType
{
    /// <summary>No compilation: the value of an uninitialized request.</summary>
    Unset = 0,

    /// <summary>Direct or indirect <c>eval</c>, or <c>ShadowRealm.prototype.evaluate</c>.</summary>
    Eval = 1,

    /// <summary>A dynamic function constructor such as <c>Function</c>.</summary>
    Function = 2,

    /// <summary>A host string timer, such as HTML <c>setTimeout</c> with a string.</summary>
    Timer = 3,
}

/// <summary>The arguments of HostEnsureCanCompileStrings.</summary>
/// <param name="Type">The compilation that asks.</param>
/// <param name="Code">The whole source text, as it will be parsed.</param>
/// <param name="Trusted">Whether every argument that made <paramref name="Code"/>
/// was an object whose HostGetCodeForEval text is its own string, so the host
/// vouched for the source. Always false for a timer.</param>
public readonly record struct StringCompilationRequest(StringCompilationType Type, string Code, bool Trusted);
