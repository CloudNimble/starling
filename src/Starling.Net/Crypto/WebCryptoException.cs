// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Crypto;

/// <summary>The error a Web Crypto operation reports. Each kind except
/// <see cref="Type"/> names a <c>DOMException</c>; <see cref="Type"/> is an
/// ECMAScript <c>TypeError</c>.</summary>
public enum WebCryptoErrorKind
{
    Unknown,
    NotSupported,
    Syntax,
    InvalidAccess,
    Data,
    Operation,
    Type,
}

// Every instance carries a kind, so the standard constructor set does not apply.
#pragma warning disable RCS1194
public sealed class WebCryptoException(WebCryptoErrorKind kind, string message) : Exception(message)
{
    public WebCryptoErrorKind Kind { get; } = kind;

    /// <summary>The <c>DOMException</c> name, or null for a <c>TypeError</c>.</summary>
    public string? DomExceptionName => Kind switch
    {
        WebCryptoErrorKind.NotSupported => "NotSupportedError",
        WebCryptoErrorKind.Syntax => "SyntaxError",
        WebCryptoErrorKind.InvalidAccess => "InvalidAccessError",
        WebCryptoErrorKind.Data => "DataError",
        WebCryptoErrorKind.Operation => "OperationError",
        _ => null,
    };

    internal static WebCryptoException NotSupportedError(string message) => new(WebCryptoErrorKind.NotSupported, message);

    internal static WebCryptoException SyntaxError(string message) => new(WebCryptoErrorKind.Syntax, message);

    internal static WebCryptoException InvalidAccessError(string message) => new(WebCryptoErrorKind.InvalidAccess, message);

    internal static WebCryptoException DataError(string message) => new(WebCryptoErrorKind.Data, message);

    internal static WebCryptoException OperationError(string message) => new(WebCryptoErrorKind.Operation, message);
}
#pragma warning restore RCS1194
