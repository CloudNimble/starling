// SPDX-License-Identifier: Apache-2.0
namespace Starling.Engine;

/// <summary>A form's encoded entries, sent as the body of a POST navigation.</summary>
/// <param name="Body">The encoded entries; empty for a form with none.</param>
/// <param name="ContentType">The <c>Content-Type</c> header value, including any multipart boundary.</param>
public sealed record FormPost(ReadOnlyMemory<byte> Body, string ContentType);
