// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Events;

/// <summary>Whether the violated policy was enforced or only monitored.</summary>
public enum ViolationDisposition
{
    Unknown = 0,
    Enforce,
    Report,
}

/// <summary>SecurityPolicyViolationEvent — [CSP §5.1](https://w3c.github.io/webappsec-csp/#violation-events).</summary>
public class SecurityPolicyViolationEvent : Event
{
    public SecurityPolicyViolationEvent(string type, EventInit init = default) : base(type, init) { }

    public string DocumentURI { get; init; } = string.Empty;
    public string Referrer { get; init; } = string.Empty;
    public string BlockedURI { get; init; } = string.Empty;
    public string EffectiveDirective { get; init; } = string.Empty;

    /// <summary>The historical name of <see cref="EffectiveDirective"/>, which a constructed event may set apart.</summary>
    public string ViolatedDirective { get; init; } = string.Empty;
    public string OriginalPolicy { get; init; } = string.Empty;
    public string SourceFile { get; init; } = string.Empty;
    public string Sample { get; init; } = string.Empty;
    public ViolationDisposition Disposition { get; init; } = ViolationDisposition.Enforce;
    public ushort StatusCode { get; init; }
    public uint LineNumber { get; init; }
    public uint ColumnNumber { get; init; }
}
