// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting;

/// <summary>A navigation that a page started and only the host can finish, because it needs another document.
/// The page has already fired <c>navigate</c> and no listener canceled or intercepted it.</summary>
public abstract record DocumentNavigationRequest
{
    private DocumentNavigationRequest()
    {
    }

    /// <summary>Load <paramref name="Url"/>. <paramref name="Replace"/> replaces the current history entry
    /// instead of adding one. <see cref="Post"/> is the body of a POST form submission.</summary>
    public sealed record Load(string Url, bool Replace) : DocumentNavigationRequest
    {
        public FormPostBody? Post { get; init; }
    }

    /// <summary>Load the current entry's URL again.</summary>
    public sealed record Reload : DocumentNavigationRequest;

    /// <summary>Move <paramref name="Delta"/> entries through the session history, to an entry of another document.</summary>
    public sealed record Traverse(int Delta) : DocumentNavigationRequest;
}

/// <summary>The encoded entries of a POST form submission. <paramref name="ContentType"/> includes any
/// multipart boundary.</summary>
public sealed record FormPostBody(IReadOnlyList<FormEntry> Entries, ReadOnlyMemory<byte> Body, string ContentType);
