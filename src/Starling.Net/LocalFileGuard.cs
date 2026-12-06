// SPDX-License-Identifier: Apache-2.0
using Starling.Common;
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net;

/// <summary>The host's choice of what a top-level <c>file:</c> page may read
/// from script and through CORS requests.</summary>
public abstract record LocalFileAccess
{
    private LocalFileAccess()
    {
    }

    /// <summary>Scripts and CORS requests read no local file. Elements still
    /// embed local files without CORS.</summary>
    public static LocalFileAccess Strict { get; } = new StrictAccess();

    /// <summary>A top-level <c>file:</c> page and its <c>file:</c> frames also
    /// read regular files inside the page's directory tree from script and
    /// through CORS requests.</summary>
    public static LocalFileAccess PageDirectory { get; } = new PageDirectoryAccess();

    /// <summary>The reads of a top-level document at <paramref name="documentUrl"/>.</summary>
    public LocalFileReads ForTopLevel(StarlingUrl documentUrl)
    {
        ArgumentNullException.ThrowIfNull(documentUrl);
        if (!documentUrl.IsFile)
        {
            return LocalFileReads.None.Instance;
        }

        return this is PageDirectoryAccess
            && Path.GetDirectoryName(documentUrl.ToFileSystemPath()) is { Length: > 0 } directory
            && RealPath.Resolve(directory) is { } root
            ? new LocalFileReads.Tree(root)
            : LocalFileReads.EmbedOnly.Instance;
    }

    private sealed record StrictAccess : LocalFileAccess;

    private sealed record PageDirectoryAccess : LocalFileAccess;
}

/// <summary>What one document may read from local files.</summary>
public abstract record LocalFileReads
{
    private LocalFileReads()
    {
    }

    /// <summary>A document that is not a <c>file:</c> document reads no local file.</summary>
    public sealed record None : LocalFileReads
    {
        public static None Instance { get; } = new();
    }

    /// <summary>A <c>file:</c> document embeds any local file without CORS and
    /// reads none from script or through a CORS request.</summary>
    public sealed record EmbedOnly : LocalFileReads
    {
        public static EmbedOnly Instance { get; } = new();
    }

    /// <summary>A <c>file:</c> document that embeds any local file and also reads
    /// regular files under <paramref name="RealRoot"/> from script and through CORS requests.</summary>
    /// <param name="RealRoot">The top-level page's directory, with every link resolved.</param>
    public sealed record Tree(string RealRoot) : LocalFileReads;
}

/// <summary>
/// The one decision on a document's local file reads. Every read of a
/// <c>file:</c> URL goes through it, and each read it refuses logs one console
/// error that names the requested URL.
/// </summary>
public sealed class LocalFileGuard
{
    private const string NotLocal = "only a file: page may load file: URLs";
    private const string NullOrigin = "cross-origin requests to file: URLs are not allowed from origin 'null'";
    private const string Outside = "the file is outside the page's directory";

    private readonly Action<string> _reportRefusal;

    /// <summary>A guard for one document.</summary>
    /// <param name="reads">What the document may read.</param>
    /// <param name="reportRefusal">Logs a console error. Runs on the fetching thread.</param>
    public LocalFileGuard(LocalFileReads reads, Action<string> reportRefusal)
    {
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(reportRefusal);
        Reads = reads;
        _reportRefusal = reportRefusal;
    }

    public LocalFileReads Reads { get; }

    /// <summary>The guard of a frame's document or a worker at <paramref name="url"/>
    /// that this guard's document creates. A <c>file:</c> frame or worker
    /// inherits a directory grant unless a sandbox gives it an opaque origin of its own.</summary>
    public LocalFileGuard ForNested(StarlingUrl? url, bool sandboxedOrigin)
    {
        LocalFileReads reads = url is not { IsFile: true } ? LocalFileReads.None.Instance
            : Reads is LocalFileReads.Tree && !sandboxedOrigin ? Reads
            : LocalFileReads.EmbedOnly.Instance;
        return new LocalFileGuard(reads, _reportRefusal);
    }

    /// <summary>Whether the document may embed <paramref name="url"/> without
    /// CORS, as an element or a frame. True for a URL that is not a file. A
    /// refusal is logged.</summary>
    public bool MayEmbed(StarlingUrl url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsFile || Reads is not LocalFileReads.None)
        {
            return true;
        }

        Refuse(url, NotLocal);
        return false;
    }

    /// <summary>Reads <paramref name="url"/> for an element that embeds it
    /// without CORS. The response is opaque.</summary>
    /// <param name="url">A <c>file:</c> URL.</param>
    /// <param name="maxBytes">The largest file to read.</param>
    /// <param name="ct">Cancels the read, which then throws <see cref="OperationCanceledException"/>.</param>
    public Task<Result<byte[], string>> EmbedAsync(StarlingUrl url, int maxBytes, CancellationToken ct)
    {
        RequireFile(url);
        return MayEmbed(url)
            ? GuardedFetch.ReadRegularFileAsync(url.ToFileSystemPath(), maxBytes, ct)
            : Task.FromResult(Result<byte[], string>.Err(Message(url, NotLocal)));
    }

    /// <summary>Reads <paramref name="url"/> for script or for a CORS request.
    /// Only a directory grant allows it, and only for a file whose real path
    /// lies under the grant's root. The response counts as same-origin.</summary>
    /// <param name="url">A <c>file:</c> URL.</param>
    /// <param name="maxBytes">The largest file to read.</param>
    /// <param name="ct">Cancels the read, which then throws <see cref="OperationCanceledException"/>.</param>
    public Task<Result<byte[], string>> ReadAsync(StarlingUrl url, int maxBytes, CancellationToken ct)
    {
        RequireFile(url);
        switch (Reads)
        {
            case LocalFileReads.Tree tree:
                // The real path is what the read opens, so a link or a ".." that
                // leads out of the tree is outside whatever the URL says.
                if (RealPath.Resolve(url.ToFileSystemPath()) is { } real && RealPath.IsUnder(real, tree.RealRoot))
                {
                    return ReadUnderTreeAsync(url, real, maxBytes, ct);
                }

                return Refused(url, Outside);
            case LocalFileReads.EmbedOnly:
                return Refused(url, NullOrigin);
            default:
                return Refused(url, NotLocal);
        }
    }

    /// <summary>The Content-Type a local file is served with, from its
    /// extension, or null for an extension without one.</summary>
    public static string? ContentTypeOf(StarlingUrl url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return Path.GetExtension(url.Path).ToLowerInvariant() switch
        {
            ".js" or ".mjs" or ".cjs" => "text/javascript",
            ".css" => "text/css",
            ".json" => "application/json",
            ".html" or ".htm" => "text/html",
            ".xhtml" or ".xht" => "application/xhtml+xml",
            ".xml" => "application/xml",
            ".svg" => "image/svg+xml",
            ".wasm" => "application/wasm",
            ".txt" => "text/plain",
            _ => null,
        };
    }

    // The read's own error names the resolved real path, which the page must
    // not learn, so the error names the requested URL instead.
    private static async Task<Result<byte[], string>> ReadUnderTreeAsync(StarlingUrl url, string real, int maxBytes, CancellationToken ct)
    {
        var file = await GuardedFetch.ReadRegularFileAsync(real, maxBytes, ct).ConfigureAwait(false);
        return file.IsOk ? file : Result<byte[], string>.Err($"{url} could not be read as a regular file of at most {maxBytes} bytes.");
    }

    private static void RequireFile(StarlingUrl url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsFile)
        {
            throw new ArgumentException("The URL is not a file: URL.", nameof(url));
        }
    }

    private Task<Result<byte[], string>> Refused(StarlingUrl url, string reason)
    {
        Refuse(url, reason);
        return Task.FromResult(Result<byte[], string>.Err(Message(url, reason)));
    }

    private void Refuse(StarlingUrl url, string reason) => _reportRefusal(Message(url, reason));

    private static string Message(StarlingUrl url, string reason) => $"Blocked loading {url}: {reason}.";
}

/// <summary>Resolves a path the way the file system opens it: every link in
/// every component, and each ".." after the link before it.</summary>
internal static class RealPath
{
    // The limit of links that POSIX path resolution follows.
    private const int MaxLinks = 40;

    /// <summary>The path with every link resolved, or null for a path that is
    /// not fully qualified or that has too many links.</summary>
    public static string? Resolve(string path)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetPathRoot(path) is not { Length: > 0 } root)
        {
            return null;
        }

        var pending = new Stack<string>();
        Push(pending, path[root.Length..]);
        var current = root;
        var links = 0;
        while (pending.TryPop(out var part))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == "..")
            {
                current = Path.GetDirectoryName(current) ?? root;
                continue;
            }

            var next = Path.Join(current, part);
            string? target;
            try
            {
                target = new FileInfo(next).LinkTarget;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            if (target is null)
            {
                current = next;
                continue;
            }

            if (++links > MaxLinks)
            {
                return null;
            }

            if (Path.GetPathRoot(target) is { Length: > 0 } targetRoot)
            {
                current = targetRoot;
                target = target[targetRoot.Length..];
            }

            Push(pending, target);
        }

        return current;
    }

    /// <summary>Whether <paramref name="path"/> lies inside <paramref name="root"/>.
    /// Both are resolved paths.</summary>
    public static bool IsUnder(string path, string root)
    {
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.Ordinal);
    }

    private static void Push(Stack<string> pending, string relative)
    {
        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            pending.Push(parts[i]);
        }
    }
}
