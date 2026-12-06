// SPDX-License-Identifier: Apache-2.0
using System.Diagnostics;

namespace Starling.Net.Http;

/// <summary>The redirects before the final response, as
/// <see cref="Stopwatch.GetTimestamp"/> values: the start of the first fetch
/// and the end of the last redirect response.</summary>
public sealed record RedirectTiming(long Start, long End, int Count);

/// <summary>The fetch of a document's response, as <see cref="Stopwatch.GetTimestamp"/> values.</summary>
/// <param name="FetchStart">When the fetch of the final URL started.</param>
/// <param name="Response">The final response's request and response times.</param>
public sealed record DocumentFetchTiming(long FetchStart, ResponseTiming Response)
{
    /// <summary>Null when there was no redirect, or when a redirect left the
    /// final response's origin (Navigation Timing 2 hides those).</summary>
    public RedirectTiming? Redirects { get; init; }
}
