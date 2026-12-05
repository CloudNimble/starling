// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Net.Crypto;

namespace Starling.Net.Tests.Crypto;

internal static class CryptoTestKeys
{
    public static readonly SubtleCrypto Subtle = new();

    public static byte[] Hex(string hex) => Convert.FromHexString(hex);

    public static byte[] Ascii(string text) => System.Text.Encoding.ASCII.GetBytes(text);

    public static string Base64Url(string hex) => System.Buffers.Text.Base64Url.EncodeToString(Hex(hex));

    public static WebCryptoKey Raw(ImportParams parameters, byte[] bytes, KeyUsages usages, bool extractable = true) =>
        Subtle.ImportKey(KeyFormat.Raw, new KeyData.Bytes(bytes), parameters, extractable, usages);

    public static WebCryptoKey Jwk(ImportParams parameters, JsonWebKey jwk, KeyUsages usages, bool extractable = true) =>
        Subtle.ImportKey(KeyFormat.Jwk, new KeyData.Jwk(jwk), parameters, extractable, usages);

    public static JsonWebKey Rfc7515RsaPrivate => new()
    {
        Kty = "RSA",
        N = PublishedVectors.Rfc7515RsaN,
        E = PublishedVectors.Rfc7515RsaE,
        D = PublishedVectors.Rfc7515RsaD,
        P = PublishedVectors.Rfc7515RsaP,
        Q = PublishedVectors.Rfc7515RsaQ,
        Dp = PublishedVectors.Rfc7515RsaDp,
        Dq = PublishedVectors.Rfc7515RsaDq,
        Qi = PublishedVectors.Rfc7515RsaQi,
    };

    public static JsonWebKey Rfc7516RsaPrivate => new()
    {
        Kty = "RSA",
        N = PublishedVectors.Rfc7516RsaN,
        E = PublishedVectors.Rfc7516RsaE,
        D = PublishedVectors.Rfc7516RsaD,
        P = PublishedVectors.Rfc7516RsaP,
        Q = PublishedVectors.Rfc7516RsaQ,
        Dp = PublishedVectors.Rfc7516RsaDp,
        Dq = PublishedVectors.Rfc7516RsaDq,
        Qi = PublishedVectors.Rfc7516RsaQi,
    };

    public static void ShouldFail(Action action, WebCryptoErrorKind kind) =>
        action.Should().Throw<WebCryptoException>().Which.Kind.Should().Be(kind);
}
