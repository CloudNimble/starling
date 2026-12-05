// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Http;

/// <summary>The phases of opening one connection, as <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>
/// values.</summary>
public sealed record ConnectionTiming(long DomainLookupStart, long DomainLookupEnd, long ConnectStart, long ConnectEnd)
{
    /// <summary>The start of the TLS handshake. Null for a connection without TLS.</summary>
    public long? SecureConnectionStart { get; init; }
}

/// <summary>When one request was sent and its response arrived, as
/// <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> values.</summary>
public sealed record ResponseTiming(long RequestStart, long ResponseStart, long ResponseEnd)
{
    /// <summary>The connection that this request opened. Null when the request
    /// reused a pooled connection.</summary>
    public ConnectionTiming? Connection { get; init; }
}
