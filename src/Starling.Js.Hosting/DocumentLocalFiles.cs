// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Net;
using Starling.Url;

namespace Starling.Js.Hosting;

/// <summary>
/// The local file guard of each document. The host gives a top-level document
/// and a worker's stand-in document theirs. A frame's document derives its
/// guard from its container's when it is asked for.
/// </summary>
public static class DocumentLocalFiles
{
    private static readonly ConditionalWeakTable<Document, LocalFileGuard> Guards = [];

    public static void Set(Document document, LocalFileGuard guard)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(guard);
        Guards.AddOrUpdate(document, guard);
    }

    /// <summary>The guard of <paramref name="document"/>, or null when neither
    /// it nor a document that contains it has one.</summary>
    public static LocalFileGuard? For(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var frames = new List<Document>();
        var current = document;
        LocalFileGuard? guard;
        while (!Guards.TryGetValue(current, out guard))
        {
            if (FrameContext.FrameOf(current)?.OwnerDocument is not { } container)
            {
                return null;
            }

            frames.Add(current);
            current = container;
        }

        for (var i = frames.Count - 1; i >= 0; i--)
        {
            var frame = frames[i];
            var url = FrameContext.FrameDocumentUrl(frame) is { } address && UrlParser.Parse(address) is { IsOk: true } parsed
                ? parsed.Value
                : null;
            guard = guard.ForNested(url, frame.SandboxedOrigin is not null);
        }

        return guard;
    }
}
