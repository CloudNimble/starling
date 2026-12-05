// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;
using Starling.Net.Crypto;
using Starling.Spec;
using static Starling.Net.Tests.Crypto.CryptoTestKeys;

namespace Starling.Net.Tests.Crypto;

/// <summary>Malformed or extreme inputs reject with a Web Crypto error instead of
/// leaking a platform exception.</summary>
[TestClass]
[Spec("webcrypto", "https://w3c.github.io/webcrypto/")]
public sealed class HostileInputTests
{
    private static readonly byte[] Garbage = [0x30, 0x03, 0x02, 0x01, 0x05, 0xFF];

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-pss-operations", "21.4.4")]
    public void Garbage_der_key_data_is_a_DataError()
    {
        var rsa = new RsaHashedImportParams(CryptoAlgorithm.RsaPss, DigestAlgorithm.Sha256);
        var ec = new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-256");
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes(Garbage), rsa, true, KeyUsages.Verify), WebCryptoErrorKind.Data);
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Pkcs8, new KeyData.Bytes(Garbage), rsa, true, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes(Garbage), ec, true, KeyUsages.Verify), WebCryptoErrorKind.Data);
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Pkcs8, new KeyData.Bytes(Garbage), ec, true, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes([]), ec, true, KeyUsages.Verify), WebCryptoErrorKind.Data);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsassa-pkcs1-operations", "20.9.4")]
    public void Inconsistent_private_jwk_members_are_a_DataError()
    {
        var rs256 = new RsaHashedImportParams(CryptoAlgorithm.RsassaPkcs1V15, DigestAlgorithm.Sha256);
        ShouldFail(() => Jwk(rs256, Rfc7515RsaPrivate with { D = Rfc7516RsaPrivate.D, P = Rfc7516RsaPrivate.P }, KeyUsages.Sign), WebCryptoErrorKind.Data);

        var p256 = new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-256");
        var mismatched = new JsonWebKey
        {
            Kty = "EC",
            Crv = "P-256",
            X = PublishedVectors.Rfc7515EcX,
            Y = PublishedVectors.Rfc7515EcY,
            D = Base64Url(PublishedVectors.Rfc6979P256X),
        };
        ShouldFail(() => Jwk(p256, mismatched, KeyUsages.Sign), WebCryptoErrorKind.Data);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-keygen", "20.5")]
    public void Extreme_rsa_modulus_lengths_are_an_OperationError()
    {
        foreach (var bits in new uint[] { uint.MaxValue, 65536, 0 })
        {
            ShouldFail(() => Subtle.GenerateKey(new RsaHashedKeyGenParams(CryptoAlgorithm.RsaOaep, bits, [1, 0, 1], DigestAlgorithm.Sha256), true,
                KeyUsages.Encrypt), WebCryptoErrorKind.Operation);
        }
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hkdf-operations", "30.3")]
    public void Hkdf_length_beyond_255_hash_outputs_is_an_OperationError()
    {
        var hkdfKey = Raw(new PlainImportParams(CryptoAlgorithm.Hkdf), [1, 2, 3], KeyUsages.DeriveBits, extractable: false);
        ShouldFail(() => Subtle.DeriveBits(new HkdfParams(DigestAlgorithm.Sha256, [], []), hkdfKey, 4_294_967_288), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hmac-operations", "29.6")]
    public void Extreme_hmac_lengths_are_rejected()
    {
        ShouldFail(() => Subtle.GenerateKey(new HmacKeyGenParams(DigestAlgorithm.Sha256, uint.MaxValue), true, KeyUsages.Sign), WebCryptoErrorKind.Operation);
        ShouldFail(() => Raw(new HmacImportParams(DigestAlgorithm.Sha256, uint.MaxValue), [1, 2], KeyUsages.Sign), WebCryptoErrorKind.Data);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-ctr-operations", "26.4.1")]
    public void Out_of_range_aes_parameters_are_an_OperationError()
    {
        var ctr = Raw(new PlainImportParams(CryptoAlgorithm.AesCtr), new byte[16], KeyUsages.Encrypt);
        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[16], 0), ctr, [1]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[16], 129), ctr, [1]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[15], 64), ctr, [1]), WebCryptoErrorKind.Operation);

        var gcm = Raw(new PlainImportParams(CryptoAlgorithm.AesGcm), new byte[16], KeyUsages.Encrypt);
        ShouldFail(() => Subtle.Encrypt(new AesGcmParams(new byte[12], null, 255), gcm, [1]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Encrypt(new AesGcmParams([], null, null), gcm, [1]), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-oaep-operations", "22.4.1")]
    public void Oaep_plaintext_too_long_for_the_key_is_an_OperationError()
    {
        using var independent = RSA.Create(2048);
        var key = Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes(independent.ExportSubjectPublicKeyInfo()),
            new RsaHashedImportParams(CryptoAlgorithm.RsaOaep, DigestAlgorithm.Sha512), true, KeyUsages.Encrypt);
        ShouldFail(() => Subtle.Encrypt(new RsaOaepParams(null), key, new byte[200]), WebCryptoErrorKind.Operation);
    }
}
