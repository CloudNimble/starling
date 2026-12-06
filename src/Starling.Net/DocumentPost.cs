// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net;

/// <summary>The body of a form submission that loads a frame's document by POST.</summary>
/// <param name="Body">The encoded form data.</param>
/// <param name="ContentType">The <c>Content-Type</c> of <paramref name="Body"/>.</param>
public sealed record DocumentPost(ReadOnlyMemory<byte> Body, string ContentType);
