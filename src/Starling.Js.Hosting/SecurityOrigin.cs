// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Dom;
using Starling.Url;

namespace Starling.Js.Hosting;

/// <summary>
/// HTML §7.1.1 origin. A tuple origin is the same as another tuple origin with the
/// same scheme, host and port. An opaque origin is the same only as itself.
/// </summary>
public abstract class SecurityOrigin
{
    private static readonly ConditionalWeakTable<Document, SecurityOrigin> DocumentOrigins = [];

    private SecurityOrigin()
    {
    }

    /// <summary>A new opaque origin, the same only as itself.</summary>
    public static SecurityOrigin CreateOpaque() => new Opaque();

    /// <summary>URL §4.6 origin of <paramref name="url"/>. Schemes without a tuple origin
    /// get a new opaque origin on each call. The standard leaves <c>file:</c> to the
    /// implementation: every <c>file:</c> URL of one host shares one origin here, so a
    /// local page can script its local frames.</summary>
    public static SecurityOrigin ForUrl(Url.Url url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.IsFile)
        {
            return new Tuple("file", url.Host ?? "", null);
        }

        if (url.IsBlob)
        {
            return UrlParser.Parse(url.Path) is { IsOk: true } inner && (inner.Value.IsHttp || inner.Value.IsHttps)
                ? ForUrl(inner.Value)
                : CreateOpaque();
        }

        return url.Scheme is "http" or "https" or "ws" or "wss" or "ftp" && url.Host is { } host
            ? new Tuple(url.Scheme, host, url.Port)
            : CreateOpaque();
    }

    /// <summary>The origin of <paramref name="document"/>. A document whose origin was
    /// never set takes the origin of its URL once, so an opaque one stays stable.</summary>
    public static SecurityOrigin Of(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return DocumentOrigins.GetValue(document, static doc =>
            DocumentAddress.For(doc)?.ParsedInitialUrl is { } url ? ForUrl(url) : CreateOpaque());
    }

    /// <summary>Gives <paramref name="document"/> <paramref name="origin"/>, such as the
    /// origin an <c>about:blank</c> or <c>srcdoc</c> document inherits from its creator.</summary>
    public static void Assign(Document document, SecurityOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(origin);
        DocumentOrigins.AddOrUpdate(document, origin);
    }

    /// <summary>HTML "same origin".</summary>
    public abstract bool IsSameOrigin(SecurityOrigin other);

    /// <summary>HTML §7.1.1 ASCII serialization: <c>scheme://host[:port]</c>, or <c>null</c>
    /// for an opaque origin.</summary>
    public abstract string Serialize();

    /// <summary>True for an opaque origin.</summary>
    public bool IsOpaque => this is Opaque;

    public override string ToString() => Serialize();

    private sealed class Opaque : SecurityOrigin
    {
        public override bool IsSameOrigin(SecurityOrigin other) => ReferenceEquals(this, other);

        public override string Serialize() => "null";
    }

    private sealed class Tuple(string scheme, string host, int? port) : SecurityOrigin
    {
        public override bool IsSameOrigin(SecurityOrigin other) =>
            other is Tuple tuple
            && string.Equals(scheme, tuple.Scheme, StringComparison.Ordinal)
            && string.Equals(host, tuple.Host, StringComparison.Ordinal)
            && port == tuple.Port;

        // The URL parser drops a port equal to the scheme's default, so a null port is the default.
        public override string Serialize() =>
            scheme == "file" ? "null"
            : port is { } p ? $"{scheme}://{host}:{p.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : $"{scheme}://{host}";

        private string Scheme => scheme;

        private string Host => host;

        private int? Port => port;
    }
}
