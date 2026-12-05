// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>The key data of importKey: bytes for raw, spki and pkcs8, or a JWK.</summary>
public abstract class KeyData
{
    private protected KeyData() { }

    public sealed class Bytes(byte[] data) : KeyData
    {
        public byte[] Data { get; } = data;
    }

    public sealed class Jwk(JsonWebKey key) : KeyData
    {
        public JsonWebKey Key { get; } = key;
    }
}

/// <summary>The steps of the <c>SubtleCrypto</c> methods (§14.3) that follow
/// algorithm normalization. Each method throws <see cref="WebCryptoException"/>
/// where the specification throws, and runs synchronously.</summary>
public sealed class SubtleCrypto
{
    public byte[] Digest(DigestAlgorithm algorithm, byte[] data) =>
        CryptographicOperations.HashData(CryptoAlgorithms.HashName(algorithm), data);

    public byte[] Encrypt(CipherParams parameters, WebCryptoKey key, byte[] data)
    {
        RequireKey(parameters.Algorithm, key, KeyUsages.Encrypt);
        return EncryptCore(parameters, key, data);
    }

    public byte[] Decrypt(CipherParams parameters, WebCryptoKey key, byte[] data)
    {
        RequireKey(parameters.Algorithm, key, KeyUsages.Decrypt);
        return DecryptCore(parameters, key, data);
    }

    public byte[] Sign(SignatureParams parameters, WebCryptoKey key, byte[] data)
    {
        RequireKey(parameters.Algorithm, key, KeyUsages.Sign);
        return parameters switch
        {
            HmacSignatureParams => HmacKeys.Sign(key, data),
            RsassaPkcs1Params or RsaPssParams => RsaKeys.Sign(parameters, key, data),
            EcdsaParams ecdsa => EcKeys.Sign(ecdsa, key, data),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };
    }

    public bool Verify(SignatureParams parameters, WebCryptoKey key, byte[] signature, byte[] data)
    {
        RequireKey(parameters.Algorithm, key, KeyUsages.Verify);
        return parameters switch
        {
            HmacSignatureParams => HmacKeys.Verify(key, signature, data),
            RsassaPkcs1Params or RsaPssParams => RsaKeys.Verify(parameters, key, signature, data),
            EcdsaParams ecdsa => EcKeys.Verify(ecdsa, key, signature, data),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };
    }

    public GeneratedKey GenerateKey(KeyGenParams parameters, bool extractable, KeyUsages usages)
    {
        switch (parameters)
        {
            case AesKeyGenParams aes:
                return Secret(AesKeys.Generate(aes, usages), extractable, usages);
            case HmacKeyGenParams hmac:
                return Secret(HmacKeys.Generate(hmac, usages), extractable, usages);
            case RsaHashedKeyGenParams rsa:
                var (rsaPublic, rsaPrivate) = RsaKeys.Generate(rsa, usages);
                return Pair(rsaPublic, rsaPrivate, extractable, usages & RsaKeys.PublicUsages(rsa.Scheme), usages & RsaKeys.PrivateUsages(rsa.Scheme));
            case EcKeyGenParams ec:
                var (ecPublic, ecPrivate) = EcKeys.Generate(ec, usages);
                return Pair(ecPublic, ecPrivate, extractable, usages & EcKeys.PublicUsages(ec.Scheme), usages & EcKeys.PrivateUsages(ec.Scheme));
            default:
                throw new ArgumentOutOfRangeException(nameof(parameters));
        }
    }

    /// <summary>A null <paramref name="length"/> is the IDL null of deriveBits.</summary>
    public byte[] DeriveBits(DeriveParams parameters, WebCryptoKey baseKey, uint? length)
    {
        RequireKey(parameters.Algorithm, baseKey, KeyUsages.DeriveBits);
        return DeriveBitsCore(parameters, baseKey, length);
    }

    public WebCryptoKey DeriveKey(
        DeriveParams parameters,
        WebCryptoKey baseKey,
        ImportParams derivedKeyImport,
        KeyLengthParams derivedKeyLength,
        bool extractable,
        KeyUsages usages)
    {
        RequireKey(parameters.Algorithm, baseKey, KeyUsages.DeriveKey);
        uint? length = derivedKeyLength switch
        {
            AesDerivedKeyParams aes => (uint)AesKeys.KeyLength(aes),
            HmacKeyLengthParams hmac => HmacKeys.KeyLength(hmac),
            KdfKeyLengthParams => null,
            _ => throw new ArgumentOutOfRangeException(nameof(derivedKeyLength)),
        };
        var secret = DeriveBitsCore(parameters, baseKey, length);
        return Import(KeyFormat.Raw, new KeyData.Bytes(secret), derivedKeyImport, extractable, usages);
    }

    public WebCryptoKey ImportKey(KeyFormat format, KeyData keyData, ImportParams parameters, bool extractable, KeyUsages usages) =>
        Import(format, keyData, parameters, extractable, usages);

    public ExportedKey ExportKey(KeyFormat format, WebCryptoKey key)
    {
        RequireExportable(key);
        return ExportCore(format, key);
    }

    public byte[] WrapKey(KeyFormat format, WebCryptoKey key, WebCryptoKey wrappingKey, CipherParams parameters)
    {
        RequireKey(parameters.Algorithm, wrappingKey, KeyUsages.WrapKey);
        RequireExportable(key);
        var bytes = ExportCore(format, key) switch
        {
            ExportedKey.Bytes exported => exported.Data,
            ExportedKey.Jwk exported => exported.Key.ToUtf8Json(),
            _ => throw new InvalidOperationException(),
        };
        return parameters is AesKwParams ? AesKeys.Wrap(wrappingKey, bytes) : EncryptCore(parameters, wrappingKey, bytes);
    }

    public WebCryptoKey UnwrapKey(
        KeyFormat format,
        byte[] wrappedKey,
        WebCryptoKey unwrappingKey,
        CipherParams parameters,
        ImportParams unwrappedKeyAlgorithm,
        bool extractable,
        KeyUsages usages)
    {
        RequireKey(parameters.Algorithm, unwrappingKey, KeyUsages.UnwrapKey);
        var bytes = parameters is AesKwParams ? AesKeys.Unwrap(unwrappingKey, wrappedKey) : DecryptCore(parameters, unwrappingKey, wrappedKey);
        KeyData keyData = format == KeyFormat.Jwk ? new KeyData.Jwk(JsonWebKey.ParseUtf8Json(bytes)) : new KeyData.Bytes(bytes);
        return Import(format, keyData, unwrappedKeyAlgorithm, extractable, usages);
    }

    private static void RequireKey(CryptoAlgorithm algorithm, WebCryptoKey key, KeyUsages usage)
    {
        if (key.Algorithm.Algorithm != algorithm)
        {
            throw WebCryptoException.InvalidAccessError($"The key is a {key.Algorithm.Name} key, not {CryptoAlgorithms.Name(algorithm)}.");
        }

        if ((key.Usages & usage) == 0)
        {
            throw WebCryptoException.InvalidAccessError($"The key does not allow \"{CryptoAlgorithms.UsageList(usage)[0]}\".");
        }
    }

    private static void RequireExportable(WebCryptoKey key)
    {
        if (key.Algorithm.Algorithm is CryptoAlgorithm.Hkdf or CryptoAlgorithm.Pbkdf2)
        {
            throw WebCryptoException.NotSupportedError($"{key.Algorithm.Name} keys cannot be exported.");
        }

        if (!key.Extractable)
        {
            throw WebCryptoException.InvalidAccessError("The key is not extractable.");
        }
    }

    private static byte[] EncryptCore(CipherParams parameters, WebCryptoKey key, byte[] data) => parameters switch
    {
        RsaOaepParams oaep => RsaKeys.Encrypt(oaep, key, data),
        AesCbcParams or AesCtrParams or AesGcmParams => AesKeys.Encrypt(parameters, key, data),
        _ => throw WebCryptoException.NotSupportedError($"{CryptoAlgorithms.Name(parameters.Algorithm)} does not encrypt."),
    };

    private static byte[] DecryptCore(CipherParams parameters, WebCryptoKey key, byte[] data) => parameters switch
    {
        RsaOaepParams oaep => RsaKeys.Decrypt(oaep, key, data),
        AesCbcParams or AesCtrParams or AesGcmParams => AesKeys.Decrypt(parameters, key, data),
        _ => throw WebCryptoException.NotSupportedError($"{CryptoAlgorithms.Name(parameters.Algorithm)} does not decrypt."),
    };

    private static byte[] DeriveBitsCore(DeriveParams parameters, WebCryptoKey baseKey, uint? length) => parameters switch
    {
        EcdhKeyDeriveParams ecdh => EcKeys.DeriveBits(ecdh, baseKey, length),
        HkdfParams or Pbkdf2Params => KdfKeys.DeriveBits(parameters, baseKey, length),
        _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
    };

    private static ExportedKey ExportCore(KeyFormat format, WebCryptoKey key) => key.Algorithm switch
    {
        AesKeyAlgorithm => AesKeys.Export(key, format),
        HmacKeyAlgorithm => HmacKeys.Export(key, format),
        RsaHashedKeyAlgorithm => RsaKeys.Export(key, format),
        EcKeyAlgorithm => EcKeys.Export(key, format),
        _ => throw WebCryptoException.NotSupportedError($"{key.Algorithm.Name} keys cannot be exported."),
    };

    private static WebCryptoKey Import(KeyFormat format, KeyData keyData, ImportParams parameters, bool extractable, KeyUsages usages)
    {
        var result = parameters switch
        {
            PlainImportParams { Name: CryptoAlgorithm.Hkdf or CryptoAlgorithm.Pbkdf2 } kdf => KdfKeys.Import(kdf.Name, format, keyData, extractable, usages),
            PlainImportParams aes => AesKeys.Import(aes.Name, format, keyData, extractable, usages),
            HmacImportParams hmac => HmacKeys.Import(hmac, format, keyData, extractable, usages),
            RsaHashedImportParams rsa => RsaKeys.Import(rsa, format, keyData, extractable, usages),
            EcKeyImportParams ec => EcKeys.Import(ec, format, keyData, extractable, usages),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };
        if (result.Type is KeyType.Secret or KeyType.Private && usages == KeyUsages.None)
        {
            throw WebCryptoException.SyntaxError("A secret or private key needs at least one usage.");
        }

        return new WebCryptoKey(result, extractable, usages);
    }

    private static GeneratedKey.Secret Secret(KeyMaterialResult result, bool extractable, KeyUsages usages)
    {
        if (usages == KeyUsages.None)
        {
            throw WebCryptoException.SyntaxError("A secret key needs at least one usage.");
        }

        return new GeneratedKey.Secret(new WebCryptoKey(result, extractable, usages));
    }

    private static GeneratedKey.Pair Pair(KeyMaterialResult publicKey, KeyMaterialResult privateKey, bool extractable, KeyUsages publicUsages, KeyUsages privateUsages)
    {
        if (privateUsages == KeyUsages.None)
        {
            throw WebCryptoException.SyntaxError("A private key needs at least one usage.");
        }

        return new GeneratedKey.Pair(new WebCryptoKey(publicKey, extractable: true, publicUsages), new WebCryptoKey(privateKey, extractable, privateUsages));
    }
}
