// SPDX-License-Identifier: Apache-2.0
using System.Globalization;

namespace Starling.Url;

/// <summary>
/// An HTML origin (<see href="https://html.spec.whatwg.org/multipage/browsers.html#concept-origin"/>).
/// A tuple origin is the same origin as another tuple with the same scheme,
/// host and port. An opaque origin is the same origin only as itself, so two
/// opaque origins that both serialize as <c>null</c> are cross-origin.
/// </summary>
/// <remarks>
/// <c>==</c>, <see cref="Equals(object)"/> and <see cref="GetHashCode"/> are
/// "same origin". Compare origins as values of this type, never as
/// serializations.
/// </remarks>
public abstract class Origin : IEquatable<Origin>
{
    private Origin()
    {
    }

    /// <summary>A new opaque origin, the same origin only as itself.</summary>
    public static Origin NewOpaque() => new Opaque();

    /// <summary>[URL] The origin of <paramref name="url"/>. A <c>blob:</c> URL
    /// takes the origin of its path when that is an HTTP(S) URL. Every other URL
    /// without a tuple origin gets a new opaque origin, so an origin derived
    /// from a URL never matches another one derived the same way.</summary>
    /// <remarks>A blob URL with a blob URL entry has the entry's origin; the
    /// caller that resolved the entry uses that instead.</remarks>
    public static Origin Of(Url url)
    {
        if (url.Scheme == "blob")
        {
            return UrlParser.Parse(url.Path) is { IsOk: true } inner && inner.Value.Scheme is "http" or "https"
                ? Of(inner.Value)
                : new Opaque();
        }

        return url.Scheme is "http" or "https" or "ws" or "wss" or "ftp" && url.Host is { } host
            ? new Tuple(url.Scheme, host, url.Port)
            : new Opaque();
    }

    public bool IsOpaque => this is Opaque;

    /// <summary>[HTML] The ASCII serialization: <c>scheme://host[:port]</c>, or
    /// <c>null</c> for an opaque origin. For headers and script-visible values
    /// only.</summary>
    public abstract string Serialize();

    public abstract bool Equals(Origin? other);

    public sealed override bool Equals(object? obj) => obj is Origin other && Equals(other);

    public abstract override int GetHashCode();

    public sealed override string ToString() => Serialize();

    public static bool operator ==(Origin? left, Origin? right) =>
        left is null ? right is null : left.Equals(right);

    public static bool operator !=(Origin? left, Origin? right) => !(left == right);

    private sealed class Tuple(string scheme, string host, int? port) : Origin
    {
        private string Scheme { get; } = scheme;
        private string Host { get; } = host;
        private int? Port { get; } = port;

        public override string Serialize() => Port is { } p
            ? string.Create(CultureInfo.InvariantCulture, $"{Scheme}://{Host}:{p}")
            : $"{Scheme}://{Host}";

        public override bool Equals(Origin? other) =>
            other is Tuple tuple && tuple.Port == Port
            && string.Equals(tuple.Scheme, Scheme, StringComparison.Ordinal)
            && string.Equals(tuple.Host, Host, StringComparison.Ordinal);

        public override int GetHashCode() => HashCode.Combine(Scheme, Host, Port);
    }

    private sealed class Opaque : Origin
    {
        public override string Serialize() => "null";

        public override bool Equals(Origin? other) => ReferenceEquals(this, other);

        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
}
