// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;
using AwesomeAssertions;
using Starling.Net.Crypto;
using Starling.Spec;
using static Starling.Net.Tests.Crypto.CryptoTestKeys;

namespace Starling.Net.Tests.Crypto;

[TestClass]
[Spec("webcrypto", "https://w3c.github.io/webcrypto/")]
public sealed class AsymmetricCryptoTests
{
    private static readonly RsaHashedImportParams Rs256 = new(CryptoAlgorithm.RsassaPkcs1V15, DigestAlgorithm.Sha256);

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsassa-pkcs1-operations", "20.9.1")]
    public void Rsassa_signs_the_RFC_7515_A_2_input_to_the_published_signature()
    {
        var key = Jwk(Rs256, Rfc7515RsaPrivate, KeyUsages.Sign);
        key.Type.Should().Be(KeyType.Private);
        var algorithm = (RsaHashedKeyAlgorithm)key.Algorithm;
        algorithm.ModulusLength.Should().Be(2048);
        algorithm.PublicExponent.ToArray().Should().Equal(1, 0, 1);
        Subtle.Sign(new RsassaPkcs1Params(), key, Hex(PublishedVectors.Rfc7515SigningInput)).Should().Equal(Hex(PublishedVectors.Rfc7515Rs256Signature));
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsassa-pkcs1-operations", "20.9.2")]
    public void Rsassa_verifies_the_published_signature_with_the_public_jwk()
    {
        var publicJwk = new JsonWebKey { Kty = "RSA", N = PublishedVectors.Rfc7515RsaN, E = PublishedVectors.Rfc7515RsaE, Alg = "RS256" };
        var key = Jwk(Rs256, publicJwk, KeyUsages.Verify);
        var signature = Hex(PublishedVectors.Rfc7515Rs256Signature);
        var input = Hex(PublishedVectors.Rfc7515SigningInput);
        Subtle.Verify(new RsassaPkcs1Params(), key, signature, input).Should().BeTrue();
        signature[10] ^= 1;
        Subtle.Verify(new RsassaPkcs1Params(), key, signature, input).Should().BeFalse();
        Subtle.Verify(new RsassaPkcs1Params(), key, signature[..10], input).Should().BeFalse();
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsassa-pkcs1-operations", "20.9.4")]
    public void Rsa_jwk_import_checks_usages_kty_use_alg_and_ext()
    {
        var jwk = Rfc7515RsaPrivate;
        ShouldFail(() => Jwk(Rs256, jwk, KeyUsages.Verify), WebCryptoErrorKind.Syntax);
        ShouldFail(() => Jwk(Rs256, jwk with { Kty = "EC" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(Rs256, jwk with { Use = "enc" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(Rs256, jwk with { Alg = "RS384" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(Rs256, jwk with { Alg = "PS256" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(Rs256, jwk with { Ext = false }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(Rs256, jwk with { Qi = null }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(Rs256, jwk with { N = "!!" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsassa-pkcs1-operations", "20.9.5")]
    public void Rsa_export_formats_round_trip_and_match_an_independent_reader()
    {
        var privateKey = Jwk(Rs256, Rfc7515RsaPrivate, KeyUsages.Sign);
        var jwk = ((ExportedKey.Jwk)Subtle.ExportKey(KeyFormat.Jwk, privateKey)).Key;
        jwk.N.Should().Be(PublishedVectors.Rfc7515RsaN);
        jwk.D.Should().Be(PublishedVectors.Rfc7515RsaD);
        jwk.Qi.Should().Be(PublishedVectors.Rfc7515RsaQi);
        jwk.Alg.Should().Be("RS256");
        jwk.KeyOps.Should().Equal("sign");

        var pkcs8 = ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Pkcs8, privateKey)).Data;
        using var independent = RSA.Create();
        independent.ImportPkcs8PrivateKey(pkcs8, out _);
        independent.SignData(Hex(PublishedVectors.Rfc7515SigningInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .Should().Equal(Hex(PublishedVectors.Rfc7515Rs256Signature));

        var spkiKey = Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes(independent.ExportSubjectPublicKeyInfo()), Rs256, true, KeyUsages.Verify);
        Subtle.Verify(new RsassaPkcs1Params(), spkiKey, Hex(PublishedVectors.Rfc7515Rs256Signature), Hex(PublishedVectors.Rfc7515SigningInput)).Should().BeTrue();
        ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Spki, spkiKey)).Data.Should().Equal(independent.ExportSubjectPublicKeyInfo());

        ShouldFail(() => Subtle.ExportKey(KeyFormat.Spki, privateKey), WebCryptoErrorKind.InvalidAccess);
        ShouldFail(() => Subtle.ExportKey(KeyFormat.Pkcs8, spkiKey), WebCryptoErrorKind.InvalidAccess);
        ShouldFail(() => Subtle.ExportKey(KeyFormat.Raw, spkiKey), WebCryptoErrorKind.NotSupported);
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes([.. independent.ExportSubjectPublicKeyInfo(), 0]), Rs256, true, KeyUsages.Verify), WebCryptoErrorKind.Data);
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Pkcs8, new KeyData.Bytes(pkcs8), Rs256, true, KeyUsages.Verify), WebCryptoErrorKind.Syntax);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-oaep-operations", "22.4.2")]
    public void Rsa_oaep_decrypts_the_RFC_7516_A_1_encrypted_key()
    {
        var key = Jwk(new RsaHashedImportParams(CryptoAlgorithm.RsaOaep, DigestAlgorithm.Sha1), Rfc7516RsaPrivate with { Alg = "RSA-OAEP" }, KeyUsages.Decrypt);
        Subtle.Decrypt(new RsaOaepParams(null), key, Hex(PublishedVectors.Rfc7516EncryptedKey)).Should().Equal(Hex(PublishedVectors.Rfc7516Cek));
        ShouldFail(() => Subtle.Decrypt(new RsaOaepParams(null), key, new byte[256]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Decrypt(new RsaOaepParams([1]), key, Hex(PublishedVectors.Rfc7516EncryptedKey)), WebCryptoErrorKind.NotSupported);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-oaep-operations", "22.4")]
    public void Rsa_oaep_generated_pair_encrypts_and_decrypts()
    {
        var pair = (GeneratedKey.Pair)Subtle.GenerateKey(
            new RsaHashedKeyGenParams(CryptoAlgorithm.RsaOaep, 2048, [1, 0, 1], DigestAlgorithm.Sha256), false,
            KeyUsages.Encrypt | KeyUsages.Decrypt | KeyUsages.WrapKey);
        pair.PublicKey.Usages.Should().Be(KeyUsages.Encrypt | KeyUsages.WrapKey);
        pair.PublicKey.Extractable.Should().BeTrue();
        pair.PrivateKey.Usages.Should().Be(KeyUsages.Decrypt);
        pair.PrivateKey.Extractable.Should().BeFalse();
        var ciphertext = Subtle.Encrypt(new RsaOaepParams([]), pair.PublicKey, Ascii("message"));
        Subtle.Decrypt(new RsaOaepParams(null), pair.PrivateKey, ciphertext).Should().Equal(Ascii("message"));
        ShouldFail(() => Subtle.Encrypt(new RsaOaepParams(null), pair.PublicKey, new byte[256]), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-pss-operations", "21.4")]
    public void Rsa_pss_signs_and_verifies_with_a_digest_length_salt()
    {
        var pss = new RsaHashedImportParams(CryptoAlgorithm.RsaPss, DigestAlgorithm.Sha256);
        var privateKey = Jwk(pss, Rfc7515RsaPrivate with { Alg = "PS256" }, KeyUsages.Sign);
        var publicKey = Jwk(pss, new JsonWebKey { Kty = "RSA", N = PublishedVectors.Rfc7515RsaN, E = PublishedVectors.Rfc7515RsaE }, KeyUsages.Verify);
        var message = Ascii("message");
        var signature = Subtle.Sign(new RsaPssParams(32), privateKey, message);

        using var independent = RSA.Create();
        independent.ImportParameters(new RSAParameters { Modulus = System.Buffers.Text.Base64Url.DecodeFromChars(PublishedVectors.Rfc7515RsaN), Exponent = [1, 0, 1] });
        independent.VerifyData(message, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss).Should().BeTrue();
        Subtle.Verify(new RsaPssParams(32), publicKey, signature, message).Should().BeTrue();
        Subtle.Verify(new RsaPssParams(32), publicKey, signature, Ascii("other")).Should().BeFalse();
        ShouldFail(() => Subtle.Sign(new RsaPssParams(0), privateKey, message), WebCryptoErrorKind.NotSupported);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#rsa-keygen", "20.5")]
    public void Rsa_generate_validates_parameters_and_usages()
    {
        var gen = new RsaHashedKeyGenParams(CryptoAlgorithm.RsassaPkcs1V15, 2048, [1, 0, 1], DigestAlgorithm.Sha256);
        ShouldFail(() => Subtle.GenerateKey(gen with { PublicExponent = [4] }, true, KeyUsages.Sign), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.GenerateKey(gen with { PublicExponent = [1] }, true, KeyUsages.Sign), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.GenerateKey(gen with { ModulusLength = 2 }, true, KeyUsages.Sign), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.GenerateKey(gen, true, KeyUsages.Encrypt), WebCryptoErrorKind.Syntax);
        ShouldFail(() => Subtle.GenerateKey(gen, true, KeyUsages.Verify), WebCryptoErrorKind.Syntax);

        var pair = (GeneratedKey.Pair)Subtle.GenerateKey(gen with { PublicExponent = [0, 1, 0, 1] }, true, KeyUsages.Sign | KeyUsages.Verify);
        ((RsaHashedKeyAlgorithm)pair.PrivateKey.Algorithm).PublicExponent.ToArray().Should().Equal(0, 1, 0, 1);
        var signature = Subtle.Sign(new RsassaPkcs1Params(), pair.PrivateKey, [1, 2, 3]);
        Subtle.Verify(new RsassaPkcs1Params(), pair.PublicKey, signature, [1, 2, 3]).Should().BeTrue();
        ShouldFail(() => Subtle.Verify(new RsassaPkcs1Params(), pair.PrivateKey, signature, [1, 2, 3]), WebCryptoErrorKind.InvalidAccess);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#ecdsa-operations", "23.7.2")]
    public void Ecdsa_verifies_RFC_6979_and_RFC_7515_signatures()
    {
        var raw = Hex("04" + PublishedVectors.Rfc6979P256Ux + PublishedVectors.Rfc6979P256Uy);
        var p256 = new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-256");
        var key = Raw(p256, raw, KeyUsages.Verify);
        var signature = Hex(PublishedVectors.Rfc6979P256Sha256SampleR + PublishedVectors.Rfc6979P256Sha256SampleS);
        Subtle.Verify(new EcdsaParams(DigestAlgorithm.Sha256), key, signature, Ascii("sample")).Should().BeTrue();
        Subtle.Verify(new EcdsaParams(DigestAlgorithm.Sha384), key, signature, Ascii("sample")).Should().BeFalse();
        Subtle.Verify(new EcdsaParams(DigestAlgorithm.Sha256), key, signature[..63], Ascii("sample")).Should().BeFalse();

        var jwk = new JsonWebKey { Kty = "EC", Crv = "P-256", X = PublishedVectors.Rfc7515EcX, Y = PublishedVectors.Rfc7515EcY };
        var jwsKey = Jwk(p256, jwk with { Alg = "ES256" }, KeyUsages.Verify);
        Subtle.Verify(new EcdsaParams(DigestAlgorithm.Sha256), jwsKey, Hex(PublishedVectors.Rfc7515Es256Signature), Hex(PublishedVectors.Rfc7515Es256SigningInput))
            .Should().BeTrue();
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#ecdsa-operations", "23.7.4")]
    public void Ec_jwk_private_import_exposes_the_published_public_point()
    {
        var p256 = new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-256");
        var jwk = new JsonWebKey
        {
            Kty = "EC",
            Crv = "P-256",
            X = Base64Url(PublishedVectors.Rfc6979P256Ux),
            Y = Base64Url(PublishedVectors.Rfc6979P256Uy),
            D = Base64Url(PublishedVectors.Rfc6979P256X),
        };
        var privateKey = Jwk(p256, jwk, KeyUsages.Sign);
        var exported = ((ExportedKey.Jwk)Subtle.ExportKey(KeyFormat.Jwk, privateKey)).Key;
        exported.D.Should().Be(jwk.D);
        exported.Alg.Should().BeNull();

        var signature = Subtle.Sign(new EcdsaParams(DigestAlgorithm.Sha256), privateKey, Ascii("sample"));
        signature.Should().HaveCount(64);
        var publicKey = Raw(p256, Hex("04" + PublishedVectors.Rfc6979P256Ux + PublishedVectors.Rfc6979P256Uy), KeyUsages.Verify);
        Subtle.Verify(new EcdsaParams(DigestAlgorithm.Sha256), publicKey, signature, Ascii("sample")).Should().BeTrue();

        ShouldFail(() => Jwk(p256, jwk with { Crv = "P-384" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(p256, jwk with { Alg = "ES384" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(p256, jwk with { Alg = "RS256" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(p256, jwk with { Use = "enc" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(p256, jwk with { D = Base64Url(PublishedVectors.Rfc6979P256X[2..]) }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-192"), jwk, KeyUsages.Sign), WebCryptoErrorKind.NotSupported);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#ecdsa-operations", "23.7.4")]
    public void Ec_import_rejects_points_off_the_curve_and_curve_mismatches()
    {
        var p256 = new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-256");
        var offCurve = Hex("04" + PublishedVectors.Rfc6979P256Ux + PublishedVectors.Rfc6979P256Ux);
        ShouldFail(() => Raw(p256, offCurve, KeyUsages.Verify), WebCryptoErrorKind.Data);
        ShouldFail(() => Raw(p256, Hex("02" + PublishedVectors.Rfc6979P256Ux), KeyUsages.Verify), WebCryptoErrorKind.Data);
        ShouldFail(() => Raw(p256, Hex("04" + PublishedVectors.Rfc6979P256Ux + PublishedVectors.Rfc6979P256Uy), KeyUsages.Sign), WebCryptoErrorKind.Syntax);

        using var independent = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var spki = independent.ExportSubjectPublicKeyInfo();
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes(spki), p256, true, KeyUsages.Verify), WebCryptoErrorKind.Data);
        var p384 = Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes(spki), new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-384"), true, KeyUsages.Verify);
        ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Spki, p384)).Data.Should().Equal(spki);
        var pkcs8 = independent.ExportPkcs8PrivateKey();
        var p384Private = Subtle.ImportKey(KeyFormat.Pkcs8, new KeyData.Bytes(pkcs8), new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-384"), true, KeyUsages.Sign);
        var signature = Subtle.Sign(new EcdsaParams(DigestAlgorithm.Sha384), p384Private, [1]);
        independent.VerifyData(new byte[] { 1 }, signature, HashAlgorithmName.SHA384).Should().BeTrue();
        ShouldFail(() => Subtle.ExportKey(KeyFormat.Raw, p384Private), WebCryptoErrorKind.InvalidAccess);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#ecdh-operations", "24.4.2")]
    public void Ecdh_derives_the_RFC_5903_shared_secret()
    {
        var p256 = new EcKeyImportParams(CryptoAlgorithm.Ecdh, "P-256");
        var initiator = Jwk(p256, new JsonWebKey
        {
            Kty = "EC",
            Crv = "P-256",
            X = Base64Url(PublishedVectors.Rfc5903Gix),
            Y = Base64Url(PublishedVectors.Rfc5903Giy),
            D = Base64Url(PublishedVectors.Rfc5903I),
        }, KeyUsages.DeriveBits);
        var responder = Raw(p256, Hex("04" + PublishedVectors.Rfc5903Grx + PublishedVectors.Rfc5903Gry), KeyUsages.None);
        var parameters = new EcdhKeyDeriveParams(responder);
        Subtle.DeriveBits(parameters, initiator, null).Should().Equal(Hex(PublishedVectors.Rfc5903Girx));
        Subtle.DeriveBits(parameters, initiator, 128).Should().Equal(Hex(PublishedVectors.Rfc5903Girx[..32]));

        var partial = Subtle.DeriveBits(parameters, initiator, 12);
        partial.Should().Equal(Hex(PublishedVectors.Rfc5903Girx[..4])[0], (byte)(Hex(PublishedVectors.Rfc5903Girx[..4])[1] & 0xF0));
        ShouldFail(() => Subtle.DeriveBits(parameters, initiator, 264), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.DeriveBits(new EcdhKeyDeriveParams(initiator), initiator, null), WebCryptoErrorKind.InvalidAccess);
        ShouldFail(() => Raw(p256, Hex("04" + PublishedVectors.Rfc5903Grx + PublishedVectors.Rfc5903Gry), KeyUsages.DeriveBits), WebCryptoErrorKind.Syntax);

        var other = (GeneratedKey.Pair)Subtle.GenerateKey(new EcKeyGenParams(CryptoAlgorithm.Ecdh, "P-384"), true, KeyUsages.DeriveBits);
        other.PublicKey.Usages.Should().Be(KeyUsages.None);
        ShouldFail(() => Subtle.DeriveBits(new EcdhKeyDeriveParams(other.PublicKey), initiator, null), WebCryptoErrorKind.InvalidAccess);
        var ecdsaPublic = Raw(new EcKeyImportParams(CryptoAlgorithm.Ecdsa, "P-256"), Hex("04" + PublishedVectors.Rfc5903Grx + PublishedVectors.Rfc5903Gry), KeyUsages.Verify);
        ShouldFail(() => Subtle.DeriveBits(new EcdhKeyDeriveParams(ecdsaPublic), initiator, null), WebCryptoErrorKind.InvalidAccess);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#ecdsa-operations", "23.7.3")]
    public void Ec_generate_supports_the_three_curves_and_rejects_others()
    {
        foreach (var (curve, size) in new[] { ("P-256", 64), ("P-384", 96), ("P-521", 132) })
        {
            var pair = (GeneratedKey.Pair)Subtle.GenerateKey(new EcKeyGenParams(CryptoAlgorithm.Ecdsa, curve), true, KeyUsages.Sign | KeyUsages.Verify);
            ((EcKeyAlgorithm)pair.PublicKey.Algorithm).NamedCurve.Should().Be(curve);
            var signature = Subtle.Sign(new EcdsaParams(DigestAlgorithm.Sha512), pair.PrivateKey, [7]);
            signature.Should().HaveCount(size);
            Subtle.Verify(new EcdsaParams(DigestAlgorithm.Sha512), pair.PublicKey, signature, [7]).Should().BeTrue();
            ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Raw, pair.PublicKey)).Data.Should().HaveCount(1 + size);
        }

        ShouldFail(() => Subtle.GenerateKey(new EcKeyGenParams(CryptoAlgorithm.Ecdsa, "p-256"), true, KeyUsages.Sign), WebCryptoErrorKind.NotSupported);
        ShouldFail(() => Subtle.GenerateKey(new EcKeyGenParams(CryptoAlgorithm.Ecdsa, "P-256"), true, KeyUsages.Verify), WebCryptoErrorKind.Syntax);
    }
}
