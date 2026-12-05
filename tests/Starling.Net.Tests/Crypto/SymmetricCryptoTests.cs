// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;
using AwesomeAssertions;
using Starling.Net.Crypto;
using Starling.Spec;
using static Starling.Net.Tests.Crypto.CryptoTestKeys;

namespace Starling.Net.Tests.Crypto;

[TestClass]
[Spec("webcrypto", "https://w3c.github.io/webcrypto/")]
public sealed class SymmetricCryptoTests
{
    private const KeyUsages Cipher = KeyUsages.Encrypt | KeyUsages.Decrypt;

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#sha-operations", "32")]
    public void Digest_matches_RFC_6234_abc_results()
    {
        var abc = Ascii("abc");
        Subtle.Digest(DigestAlgorithm.Sha1, abc).Should().Equal(Hex(PublishedVectors.ShaAbcSha1));
        Subtle.Digest(DigestAlgorithm.Sha256, abc).Should().Equal(Hex(PublishedVectors.ShaAbcSha256));
        Subtle.Digest(DigestAlgorithm.Sha384, abc).Should().Equal(Hex(PublishedVectors.ShaAbcSha384));
        Subtle.Digest(DigestAlgorithm.Sha512, abc).Should().Equal(Hex(PublishedVectors.ShaAbcSha512));
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hmac-operations", "31.6")]
    public void Hmac_sign_matches_RFC_4231()
    {
        var key1 = Hex(PublishedVectors.Rfc4231Case1Key);
        var data1 = Hex(PublishedVectors.Rfc4231Case1Data);
        Sign(DigestAlgorithm.Sha256, key1, data1).Should().Equal(Hex(PublishedVectors.Rfc4231Case1Sha256));
        Sign(DigestAlgorithm.Sha384, key1, data1).Should().Equal(Hex(PublishedVectors.Rfc4231Case1Sha384));
        Sign(DigestAlgorithm.Sha512, key1, data1).Should().Equal(Hex(PublishedVectors.Rfc4231Case1Sha512));
        Sign(DigestAlgorithm.Sha256, Hex(PublishedVectors.Rfc4231Case2Key), Hex(PublishedVectors.Rfc4231Case2Data))
            .Should().Equal(Hex(PublishedVectors.Rfc4231Case2Sha256));

        static byte[] Sign(DigestAlgorithm hash, byte[] key, byte[] data) =>
            Subtle.Sign(new HmacSignatureParams(), Raw(new HmacImportParams(hash, null), key, KeyUsages.Sign), data);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hmac-operations", "31.6.2")]
    public void Hmac_verify_accepts_the_published_mac_and_rejects_a_changed_one()
    {
        var key = Raw(new HmacImportParams(DigestAlgorithm.Sha256, null), Hex(PublishedVectors.Rfc4231Case2Key), KeyUsages.Verify);
        var mac = Hex(PublishedVectors.Rfc4231Case2Sha256);
        var data = Hex(PublishedVectors.Rfc4231Case2Data);
        Subtle.Verify(new HmacSignatureParams(), key, mac, data).Should().BeTrue();
        mac[0] ^= 1;
        Subtle.Verify(new HmacSignatureParams(), key, mac, data).Should().BeFalse();
        Subtle.Verify(new HmacSignatureParams(), key, mac[..16], data).Should().BeFalse();
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hmac-operations", "31.6.4")]
    public void Hmac_import_checks_the_length_member_against_the_key_data()
    {
        var bytes = new byte[16];
        var key = Raw(new HmacImportParams(DigestAlgorithm.Sha256, 121), bytes, KeyUsages.Sign);
        ((HmacKeyAlgorithm)key.Algorithm).Length.Should().Be(121);
        ShouldFail(() => Raw(new HmacImportParams(DigestAlgorithm.Sha256, 129), bytes, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Raw(new HmacImportParams(DigestAlgorithm.Sha256, 120), bytes, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Raw(new HmacImportParams(DigestAlgorithm.Sha256, 0), bytes, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Raw(new HmacImportParams(DigestAlgorithm.Sha256, null), [], KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Raw(new HmacImportParams(DigestAlgorithm.Sha256, null), bytes, KeyUsages.Encrypt), WebCryptoErrorKind.Syntax);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hmac-operations", "31.6.3")]
    public void Hmac_generate_defaults_to_the_hash_block_size()
    {
        var sha256 = (GeneratedKey.Secret)Subtle.GenerateKey(new HmacKeyGenParams(DigestAlgorithm.Sha256, null), true, KeyUsages.Sign);
        var sha512 = (GeneratedKey.Secret)Subtle.GenerateKey(new HmacKeyGenParams(DigestAlgorithm.Sha512, null), true, KeyUsages.Sign);
        ((HmacKeyAlgorithm)sha256.Key.Algorithm).Length.Should().Be(512);
        ((HmacKeyAlgorithm)sha512.Key.Algorithm).Length.Should().Be(1024);
        ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Raw, sha512.Key)).Data.Should().HaveCount(128);
        ShouldFail(() => Subtle.GenerateKey(new HmacKeyGenParams(DigestAlgorithm.Sha256, 0), true, KeyUsages.Sign), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.GenerateKey(new HmacKeyGenParams(DigestAlgorithm.Sha256, null), true, KeyUsages.None), WebCryptoErrorKind.Syntax);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hmac-operations", "31.6.5")]
    public void Hmac_jwk_round_trip_sets_alg_key_ops_and_ext()
    {
        var bytes = Hex(PublishedVectors.Rfc4231Case1Key);
        var key = Raw(new HmacImportParams(DigestAlgorithm.Sha384, null), bytes, KeyUsages.Verify | KeyUsages.Sign);
        var jwk = ((ExportedKey.Jwk)Subtle.ExportKey(KeyFormat.Jwk, key)).Key;
        jwk.Kty.Should().Be("oct");
        jwk.Alg.Should().Be("HS384");
        jwk.K.Should().Be(Base64Url(PublishedVectors.Rfc4231Case1Key));
        jwk.KeyOps.Should().Equal("sign", "verify");
        jwk.Ext.Should().BeTrue();

        var again = Jwk(new HmacImportParams(DigestAlgorithm.Sha384, null), jwk, KeyUsages.Sign);
        ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Raw, again)).Data.Should().Equal(bytes);
        ShouldFail(() => Jwk(new HmacImportParams(DigestAlgorithm.Sha256, null), jwk, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(new HmacImportParams(DigestAlgorithm.Sha384, null), jwk with { Use = "enc" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(new HmacImportParams(DigestAlgorithm.Sha384, null), jwk with { KeyOps = ["verify"] }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(new HmacImportParams(DigestAlgorithm.Sha384, null), jwk with { KeyOps = ["sign", "sign"] }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(new HmacImportParams(DigestAlgorithm.Sha384, null), jwk with { Ext = false }, KeyUsages.Sign), WebCryptoErrorKind.Data);
        ShouldFail(() => Jwk(new HmacImportParams(DigestAlgorithm.Sha384, null), jwk with { Kty = "RSA" }, KeyUsages.Sign), WebCryptoErrorKind.Data);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-cbc-operations", "28.4")]
    public void Aes_cbc_matches_SP_800_38A_F_2_1_before_the_padding_block()
    {
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesCbc), Hex(PublishedVectors.Sp80038aKey), Cipher);
        var parameters = new AesCbcParams(Hex(PublishedVectors.Sp80038aCbcIv));
        var plaintext = Hex(PublishedVectors.Sp80038aPlaintext);
        var ciphertext = Subtle.Encrypt(parameters, key, plaintext);
        ciphertext.Should().HaveCount(80);
        ciphertext[..64].Should().Equal(Hex(PublishedVectors.Sp80038aCbcCiphertext));
        Subtle.Decrypt(parameters, key, ciphertext).Should().Equal(plaintext);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-cbc-operations", "28.4.2")]
    public void Aes_cbc_rejects_bad_iv_length_and_bad_padding()
    {
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesCbc), Hex(PublishedVectors.Sp80038aKey), Cipher);
        ShouldFail(() => Subtle.Encrypt(new AesCbcParams(new byte[15]), key, [1]), WebCryptoErrorKind.Operation);

        // The published ciphertext has no PKCS #7 padding block, so its last block does not unpad.
        var unpadded = Hex(PublishedVectors.Sp80038aCbcCiphertext);
        ShouldFail(() => Subtle.Decrypt(new AesCbcParams(Hex(PublishedVectors.Sp80038aCbcIv)), key, unpadded), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Decrypt(new AesCbcParams(Hex(PublishedVectors.Sp80038aCbcIv)), key, unpadded[..20]), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-ctr-operations", "27.7")]
    public void Aes_ctr_matches_SP_800_38A_F_5_1()
    {
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesCtr), Hex(PublishedVectors.Sp80038aKey), Cipher);
        var parameters = new AesCtrParams(Hex(PublishedVectors.Sp80038aCtrCounter), 128);
        var plaintext = Hex(PublishedVectors.Sp80038aPlaintext);
        Subtle.Encrypt(parameters, key, plaintext).Should().Equal(Hex(PublishedVectors.Sp80038aCtrCiphertext));
        Subtle.Decrypt(parameters, key, Hex(PublishedVectors.Sp80038aCtrCiphertext)).Should().Equal(plaintext);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-ctr-operations", "27.7.1")]
    public void Aes_ctr_increments_only_the_low_length_bits()
    {
        // The F.5.1 counter ends in 0xff, so its second published block carries into
        // byte 14. With an 8-bit counter the carry must wrap inside byte 15 instead.
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesCtr), Hex(PublishedVectors.Sp80038aKey), Cipher);
        var plaintext = Hex(PublishedVectors.Sp80038aPlaintext);
        var published = Hex(PublishedVectors.Sp80038aCtrCiphertext);
        var wide = Subtle.Encrypt(new AesCtrParams(Hex(PublishedVectors.Sp80038aCtrCounter), 16), key, plaintext);
        var narrow = Subtle.Encrypt(new AesCtrParams(Hex(PublishedVectors.Sp80038aCtrCounter), 8), key, plaintext);
        wide.Should().Equal(published);
        narrow[..16].Should().Equal(published[..16]);
        narrow[16..32].Should().NotEqual(published[16..32]);

        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[16], 1), key, new byte[33]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[16], 0), key, [1]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[16], 129), key, [1]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[8], 64), key, [1]), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-gcm-operations", "29.4")]
    public void Aes_gcm_matches_the_published_test_cases_4_5_and_6()
    {
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesGcm), Hex(PublishedVectors.GcmKey), Cipher);
        Check(PublishedVectors.GcmCase4Iv, PublishedVectors.GcmCase4Plaintext, PublishedVectors.GcmCase4Aad, PublishedVectors.GcmCase4Ciphertext, PublishedVectors.GcmCase4Tag);
        Check(PublishedVectors.GcmCase5Iv, PublishedVectors.GcmCase5Plaintext, PublishedVectors.GcmCase5Aad, PublishedVectors.GcmCase5Ciphertext, PublishedVectors.GcmCase5Tag);
        Check(PublishedVectors.GcmCase6Iv, PublishedVectors.GcmCase6Plaintext, PublishedVectors.GcmCase6Aad, PublishedVectors.GcmCase6Ciphertext, PublishedVectors.GcmCase6Tag);

        void Check(string iv, string plaintext, string aad, string ciphertext, string tag)
        {
            var parameters = new AesGcmParams(Hex(iv), Hex(aad), null);
            var expected = Hex(ciphertext + tag);
            Subtle.Encrypt(parameters, key, Hex(plaintext)).Should().Equal(expected);
            Subtle.Decrypt(parameters, key, expected).Should().Equal(Hex(plaintext));
        }
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-gcm-operations", "29.4.1")]
    public void Aes_gcm_truncates_the_tag_to_its_most_significant_bits()
    {
        // SP 800-38D §7.1 defines a t-bit tag as MSB_t of the full tag.
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesGcm), Hex(PublishedVectors.GcmKey), Cipher);
        var expected = Hex(PublishedVectors.GcmCase4Ciphertext + PublishedVectors.GcmCase4Tag[..8]);
        var parameters = new AesGcmParams(Hex(PublishedVectors.GcmCase4Iv), Hex(PublishedVectors.GcmCase4Aad), 32);
        Subtle.Encrypt(parameters, key, Hex(PublishedVectors.GcmCase4Plaintext)).Should().Equal(expected);
        Subtle.Decrypt(parameters, key, expected).Should().Equal(Hex(PublishedVectors.GcmCase4Plaintext));

        var tag96 = new AesGcmParams(Hex(PublishedVectors.GcmCase5Iv), Hex(PublishedVectors.GcmCase5Aad), 96);
        Subtle.Encrypt(tag96, key, Hex(PublishedVectors.GcmCase5Plaintext))
            .Should().Equal(Hex(PublishedVectors.GcmCase5Ciphertext + PublishedVectors.GcmCase5Tag[..24]));
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-gcm-operations", "29.4.2")]
    public void Aes_gcm_rejects_a_changed_tag_short_input_and_bad_tag_length()
    {
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesGcm), Hex(PublishedVectors.GcmKey), Cipher);
        var sealedBytes = Hex(PublishedVectors.GcmCase4Ciphertext + PublishedVectors.GcmCase4Tag);
        sealedBytes[^1] ^= 1;
        var parameters = new AesGcmParams(Hex(PublishedVectors.GcmCase4Iv), Hex(PublishedVectors.GcmCase4Aad), null);
        ShouldFail(() => Subtle.Decrypt(parameters, key, sealedBytes), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Decrypt(parameters with { Iv = Hex(PublishedVectors.GcmCase5Iv) }, key, sealedBytes), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Decrypt(parameters, key, new byte[15]), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.Encrypt(parameters with { TagLength = 48 }, key, [1]), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-kw-operations", "30.3")]
    public void Aes_kw_wraps_raw_keys_as_RFC_3394_section_4_shows()
    {
        Check(PublishedVectors.Rfc3394Case41Kek, PublishedVectors.Rfc3394Case41KeyData, PublishedVectors.Rfc3394Case41Ciphertext);
        Check(PublishedVectors.Rfc3394Case46Kek, PublishedVectors.Rfc3394Case46KeyData, PublishedVectors.Rfc3394Case46Ciphertext);

        static void Check(string kek, string keyData, string ciphertext)
        {
            var wrapping = Raw(new PlainImportParams(CryptoAlgorithm.AesKw), Hex(kek), KeyUsages.WrapKey | KeyUsages.UnwrapKey);
            var key = Raw(new PlainImportParams(CryptoAlgorithm.AesCbc), Hex(keyData), Cipher);
            var wrapped = Subtle.WrapKey(KeyFormat.Raw, key, wrapping, new AesKwParams());
            wrapped.Should().Equal(Hex(ciphertext));
            var unwrapped = Subtle.UnwrapKey(KeyFormat.Raw, wrapped, wrapping, new AesKwParams(), new PlainImportParams(CryptoAlgorithm.AesCbc), true, KeyUsages.Encrypt);
            ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Raw, unwrapped)).Data.Should().Equal(Hex(keyData));
            unwrapped.Usages.Should().Be(KeyUsages.Encrypt);
        }
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-kw-operations", "30.3.2")]
    public void Aes_kw_unwrap_fails_the_integrity_check_on_changed_input()
    {
        var wrapping = Raw(new PlainImportParams(CryptoAlgorithm.AesKw), Hex(PublishedVectors.Rfc3394Case41Kek), KeyUsages.UnwrapKey);
        var wrapped = Hex(PublishedVectors.Rfc3394Case41Ciphertext);
        wrapped[5] ^= 1;
        ShouldFail(() => Subtle.UnwrapKey(KeyFormat.Raw, wrapped, wrapping, new AesKwParams(), new PlainImportParams(CryptoAlgorithm.AesCbc), true, KeyUsages.Encrypt), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-wrapKey", "14.3.11")]
    public void Jwk_wrapped_with_aes_gcm_unwraps_to_the_same_key()
    {
        var gcm = Raw(new PlainImportParams(CryptoAlgorithm.AesGcm), Hex(PublishedVectors.GcmKey), KeyUsages.WrapKey | KeyUsages.UnwrapKey);
        var hmac = Raw(new HmacImportParams(DigestAlgorithm.Sha256, null), Hex(PublishedVectors.Rfc4231Case2Key), KeyUsages.Sign);
        var parameters = new AesGcmParams(new byte[12], null, null);
        var wrapped = Subtle.WrapKey(KeyFormat.Jwk, hmac, gcm, parameters);

        // The wrapped payload is the JWK as JSON, decrypted here with an independent AesGcm call.
        var plaintext = new byte[wrapped.Length - 16];
        using (var aes = new AesGcm(Hex(PublishedVectors.GcmKey), 16))
        {
            aes.Decrypt(new byte[12], wrapped.AsSpan(0, plaintext.Length), wrapped.AsSpan(plaintext.Length), plaintext);
        }

        System.Text.Encoding.UTF8.GetString(plaintext).Should().Be("{\"alg\":\"HS256\",\"ext\":true,\"k\":\"SmVmZQ\",\"key_ops\":[\"sign\"],\"kty\":\"oct\"}");

        var unwrapped = Subtle.UnwrapKey(KeyFormat.Jwk, wrapped, gcm, parameters, new HmacImportParams(DigestAlgorithm.Sha256, null), false, KeyUsages.Sign);
        unwrapped.Extractable.Should().BeFalse();
        Subtle.Sign(new HmacSignatureParams(), unwrapped, Hex(PublishedVectors.Rfc4231Case2Data)).Should().Equal(Hex(PublishedVectors.Rfc4231Case2Sha256));
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#aes-gcm-operations", "29.4.4")]
    public void Aes_import_checks_length_alg_and_usages()
    {
        ShouldFail(() => Raw(new PlainImportParams(CryptoAlgorithm.AesGcm), new byte[17], Cipher), WebCryptoErrorKind.Data);
        ShouldFail(() => Raw(new PlainImportParams(CryptoAlgorithm.AesKw), new byte[16], KeyUsages.Encrypt), WebCryptoErrorKind.Syntax);
        ShouldFail(() => Raw(new PlainImportParams(CryptoAlgorithm.AesGcm), new byte[16], KeyUsages.None), WebCryptoErrorKind.Syntax);
        var jwk = new JsonWebKey { Kty = "oct", K = Base64Url(PublishedVectors.GcmKey), Alg = "A256GCM" };
        ShouldFail(() => Jwk(new PlainImportParams(CryptoAlgorithm.AesGcm), jwk, Cipher), WebCryptoErrorKind.Data);
        Jwk(new PlainImportParams(CryptoAlgorithm.AesGcm), jwk with { Alg = "A128GCM" }, Cipher).Algorithm.Should().BeOfType<AesKeyAlgorithm>()
            .Which.Length.Should().Be(128);
        ShouldFail(() => Subtle.ImportKey(KeyFormat.Spki, new KeyData.Bytes(new byte[16]), new PlainImportParams(CryptoAlgorithm.AesGcm), true, Cipher), WebCryptoErrorKind.NotSupported);
        ShouldFail(() => Subtle.GenerateKey(new AesKeyGenParams(CryptoAlgorithm.AesCtr, 64), true, Cipher), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-encrypt", "14.3.1")]
    public void Methods_check_algorithm_name_usage_and_extractability()
    {
        var key = Raw(new PlainImportParams(CryptoAlgorithm.AesCbc), new byte[16], KeyUsages.Encrypt, extractable: false);
        ShouldFail(() => Subtle.Encrypt(new AesCtrParams(new byte[16], 64), key, [1]), WebCryptoErrorKind.InvalidAccess);
        ShouldFail(() => Subtle.Decrypt(new AesCbcParams(new byte[16]), key, new byte[16]), WebCryptoErrorKind.InvalidAccess);
        ShouldFail(() => Subtle.ExportKey(KeyFormat.Raw, key), WebCryptoErrorKind.InvalidAccess);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#hkdf-operations", "33.4")]
    public void Hkdf_matches_RFC_5869_test_case_1()
    {
        var key = Raw(new PlainImportParams(CryptoAlgorithm.Hkdf), Hex(PublishedVectors.Rfc5869Case1Ikm), KeyUsages.DeriveBits, extractable: false);
        var parameters = new HkdfParams(DigestAlgorithm.Sha256, Hex(PublishedVectors.Rfc5869Case1Salt), Hex(PublishedVectors.Rfc5869Case1Info));
        Subtle.DeriveBits(parameters, key, 42 * 8).Should().Equal(Hex(PublishedVectors.Rfc5869Case1Okm));
        Subtle.DeriveBits(parameters, key, 0).Should().BeEmpty();
        ShouldFail(() => Subtle.DeriveBits(parameters, key, null), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.DeriveBits(parameters, key, 41), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.DeriveBits(parameters, key, (255 * 256) + 8), WebCryptoErrorKind.Operation);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#pbkdf2-operations", "34.4")]
    public void Pbkdf2_matches_RFC_6070_and_RFC_7914()
    {
        var password = Raw(new PlainImportParams(CryptoAlgorithm.Pbkdf2), Ascii("password"), KeyUsages.DeriveBits, extractable: false);
        Derive(password, DigestAlgorithm.Sha1, "salt", 1, 160).Should().Equal(Hex(PublishedVectors.Rfc6070C1));
        Derive(password, DigestAlgorithm.Sha1, "salt", 2, 160).Should().Equal(Hex(PublishedVectors.Rfc6070C2));
        Derive(password, DigestAlgorithm.Sha1, "salt", 4096, 160).Should().Equal(Hex(PublishedVectors.Rfc6070C4096));
        var passwd = Raw(new PlainImportParams(CryptoAlgorithm.Pbkdf2), Ascii("passwd"), KeyUsages.DeriveBits, extractable: false);
        Derive(passwd, DigestAlgorithm.Sha256, "salt", 1, 512).Should().Equal(Hex(PublishedVectors.Rfc7914Passwd));

        ShouldFail(() => Derive(password, DigestAlgorithm.Sha1, "salt", 0, 160), WebCryptoErrorKind.Operation);
        Derive(password, DigestAlgorithm.Sha1, "salt", 1, 0).Should().BeEmpty();
        ShouldFail(() => Subtle.DeriveBits(new Pbkdf2Params(DigestAlgorithm.Sha1, [], 1), password, null), WebCryptoErrorKind.Operation);

        static byte[] Derive(WebCryptoKey key, DigestAlgorithm hash, string salt, uint iterations, uint bits) =>
            Subtle.DeriveBits(new Pbkdf2Params(hash, Ascii(salt), iterations), key, bits);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#pbkdf2-operations", "34.4.2")]
    public void Kdf_keys_import_only_raw_non_extractable_and_never_export()
    {
        ShouldFail(() => Raw(new PlainImportParams(CryptoAlgorithm.Pbkdf2), [1], KeyUsages.DeriveBits, extractable: true), WebCryptoErrorKind.Syntax);
        ShouldFail(() => Raw(new PlainImportParams(CryptoAlgorithm.Hkdf), [1], KeyUsages.Sign, extractable: false), WebCryptoErrorKind.Syntax);
        ShouldFail(() => Jwk(new PlainImportParams(CryptoAlgorithm.Hkdf), new JsonWebKey { Kty = "oct" }, KeyUsages.DeriveBits, extractable: false), WebCryptoErrorKind.NotSupported);
        var key = Raw(new PlainImportParams(CryptoAlgorithm.Hkdf), [1], KeyUsages.DeriveBits, extractable: false);
        ShouldFail(() => Subtle.ExportKey(KeyFormat.Raw, key), WebCryptoErrorKind.NotSupported);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#SubtleCrypto-method-deriveKey", "14.3.7")]
    public void DeriveKey_imports_bits_of_the_derived_key_length()
    {
        var password = Raw(new PlainImportParams(CryptoAlgorithm.Pbkdf2), Ascii("passwd"), KeyUsages.DeriveKey, extractable: false);
        var parameters = new Pbkdf2Params(DigestAlgorithm.Sha256, Ascii("salt"), 1);
        var aes = Subtle.DeriveKey(parameters, password, new PlainImportParams(CryptoAlgorithm.AesGcm), new AesDerivedKeyParams(CryptoAlgorithm.AesGcm, 256), true, Cipher);
        ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Raw, aes)).Data.Should().Equal(Hex(PublishedVectors.Rfc7914Passwd[..64]));

        var hmac = Subtle.DeriveKey(parameters, password, new HmacImportParams(DigestAlgorithm.Sha256, null), new HmacKeyLengthParams(DigestAlgorithm.Sha256, null), true, KeyUsages.Sign);
        ((ExportedKey.Bytes)Subtle.ExportKey(KeyFormat.Raw, hmac)).Data.Should().Equal(Hex(PublishedVectors.Rfc7914Passwd));

        ShouldFail(() => Subtle.DeriveKey(parameters, password, new PlainImportParams(CryptoAlgorithm.AesGcm), new AesDerivedKeyParams(CryptoAlgorithm.AesGcm, 100), true, Cipher), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.DeriveKey(parameters, password, new HmacImportParams(DigestAlgorithm.Sha256, 0), new HmacKeyLengthParams(DigestAlgorithm.Sha256, 0), true, KeyUsages.Sign), WebCryptoErrorKind.Type);
        ShouldFail(() => Subtle.DeriveKey(parameters, password, new PlainImportParams(CryptoAlgorithm.Hkdf), new KdfKeyLengthParams(CryptoAlgorithm.Hkdf), false, KeyUsages.DeriveBits), WebCryptoErrorKind.Operation);
        ShouldFail(() => Subtle.DeriveBits(parameters, password, 256), WebCryptoErrorKind.InvalidAccess);
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#concept-parse-a-jwk", "13")]
    public void Parse_a_jwk_reads_json_members_and_requires_kty()
    {
        var jwk = JsonWebKey.ParseUtf8Json("{\"kty\":\"oct\",\"k\":\"AA\",\"ext\":0,\"key_ops\":[\"sign\",1]}"u8);
        jwk.Kty.Should().Be("oct");
        jwk.Ext.Should().BeFalse();
        jwk.KeyOps.Should().Equal("sign", "1");
        Action noKty = () => JsonWebKey.ParseUtf8Json("{\"k\":\"AA\"}"u8);
        noKty.Should().Throw<WebCryptoException>().Which.Kind.Should().Be(WebCryptoErrorKind.Data);
        Action notJson = () => JsonWebKey.ParseUtf8Json("{"u8);
        notJson.Should().Throw<WebCryptoException>().Which.Kind.Should().Be(WebCryptoErrorKind.Data);
    }
}
