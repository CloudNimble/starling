// SPDX-License-Identifier: Apache-2.0
using System.Numerics;
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>RSASSA-PKCS1-v1_5, RSA-PSS and RSA-OAEP (§20–§22).</summary>
internal static class RsaKeys
{
    public static KeyUsages PublicUsages(CryptoAlgorithm scheme) =>
        scheme == CryptoAlgorithm.RsaOaep ? KeyUsages.Encrypt | KeyUsages.WrapKey : KeyUsages.Verify;

    public static KeyUsages PrivateUsages(CryptoAlgorithm scheme) =>
        scheme == CryptoAlgorithm.RsaOaep ? KeyUsages.Decrypt | KeyUsages.UnwrapKey : KeyUsages.Sign;

    public static (KeyMaterialResult Public, KeyMaterialResult Private) Generate(RsaHashedKeyGenParams parameters, KeyUsages usages)
    {
        var scheme = parameters.Scheme;
        KeyChecks.RequireUsages(usages, PublicUsages(scheme) | PrivateUsages(scheme), CryptoAlgorithms.Name(scheme));

        // §20.5: validate RSA key generation parameters.
        var exponent = new BigInteger(parameters.PublicExponent, isUnsigned: true, isBigEndian: true);
        if (parameters.ModulusLength < 4 || exponent < 3 || exponent.IsEven || exponent >= BigInteger.Pow(2, (int)Math.Min(parameters.ModulusLength, 1 << 20)) - 1)
        {
            throw WebCryptoException.OperationError("The RSA modulus length or public exponent is invalid.");
        }

        if (exponent != 65537)
        {
            throw WebCryptoException.OperationError("Only the public exponent 65537 is supported.");
        }

        RSAParameters full;
        try
        {
            using var rsa = RSA.Create(checked((int)parameters.ModulusLength));
            full = rsa.ExportParameters(includePrivateParameters: true);
        }
        catch (Exception ex) when (ex is CryptographicException or OverflowException or ArgumentException)
        {
            throw WebCryptoException.OperationError("RSA key generation failed: " + ex.Message);
        }

        var algorithm = new RsaHashedKeyAlgorithm(scheme, (int)parameters.ModulusLength, parameters.PublicExponent.ToArray(), parameters.Hash);
        return (
            new KeyMaterialResult(KeyType.Public, algorithm, new RsaKeyMaterial(PublicPart(full))),
            new KeyMaterialResult(KeyType.Private, algorithm, new RsaKeyMaterial(full)));
    }

    public static KeyMaterialResult Import(RsaHashedImportParams parameters, KeyFormat format, KeyData data, bool extractable, KeyUsages usages)
    {
        var scheme = parameters.Scheme;
        var name = CryptoAlgorithms.Name(scheme);
        switch (format, data)
        {
            case (KeyFormat.Spki, KeyData.Bytes spki):
                KeyChecks.RequireUsages(usages, PublicUsages(scheme), name);
                return Result(parameters, KeyType.Public, ImportDer(spki.Data, static (rsa, bytes) =>
                {
                    rsa.ImportSubjectPublicKeyInfo(bytes, out var read);
                    return read;
                }, includePrivate: false));
            case (KeyFormat.Pkcs8, KeyData.Bytes pkcs8):
                KeyChecks.RequireUsages(usages, PrivateUsages(scheme), name);
                return Result(parameters, KeyType.Private, ImportDer(pkcs8.Data, static (rsa, bytes) =>
                {
                    rsa.ImportPkcs8PrivateKey(bytes, out var read);
                    return read;
                }, includePrivate: true));
            case (KeyFormat.Jwk, KeyData.Jwk { Key: var jwk }):
                return ImportJwk(parameters, jwk, extractable, usages);
            case (KeyFormat.Jwk, _):
                throw WebCryptoException.DataError("The key data is not a JWK.");
            default:
                throw WebCryptoException.NotSupportedError($"{name} keys cannot be imported as {format}.");
        }
    }

    public static ExportedKey Export(WebCryptoKey key, KeyFormat format)
    {
        var material = (RsaKeyMaterial)key.Material;
        var algorithm = (RsaHashedKeyAlgorithm)key.Algorithm;
        switch (format)
        {
            case KeyFormat.Spki:
                RequireType(key, KeyType.Public, "spki");
                using (var rsa = material.Create())
                {
                    return new ExportedKey.Bytes(rsa.ExportSubjectPublicKeyInfo());
                }
            case KeyFormat.Pkcs8:
                RequireType(key, KeyType.Private, "pkcs8");
                using (var rsa = material.Create())
                {
                    return new ExportedKey.Bytes(rsa.ExportPkcs8PrivateKey());
                }
            case KeyFormat.Jwk:
                var p = material.Parameters;
                var isPrivate = key.Type == KeyType.Private;
                return new ExportedKey.Jwk(new JsonWebKey
                {
                    Kty = "RSA",
                    Alg = JwkAlg(algorithm.Algorithm, algorithm.Hash),
                    N = UInt(p.Modulus!),
                    E = UInt(p.Exponent!),
                    D = isPrivate ? UInt(p.D!) : null,
                    P = isPrivate ? UInt(p.P!) : null,
                    Q = isPrivate ? UInt(p.Q!) : null,
                    Dp = isPrivate ? UInt(p.DP!) : null,
                    Dq = isPrivate ? UInt(p.DQ!) : null,
                    Qi = isPrivate ? UInt(p.InverseQ!) : null,
                    KeyOps = CryptoAlgorithms.UsageList(key.Usages),
                    Ext = key.Extractable,
                });
            default:
                throw WebCryptoException.NotSupportedError($"{algorithm.Name} keys cannot be exported as {format}.");
        }
    }

    public static byte[] Sign(SignatureParams parameters, WebCryptoKey key, byte[] message)
    {
        RequireType(key, KeyType.Private, "sign with");
        var algorithm = (RsaHashedKeyAlgorithm)key.Algorithm;
        var padding = SignaturePadding(parameters, algorithm.Hash);
        try
        {
            using var rsa = ((RsaKeyMaterial)key.Material).Create();
            return rsa.SignData(message, CryptoAlgorithms.HashName(algorithm.Hash), padding);
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.OperationError("RSA signing failed: " + ex.Message);
        }
    }

    public static bool Verify(SignatureParams parameters, WebCryptoKey key, byte[] signature, byte[] message)
    {
        RequireType(key, KeyType.Public, "verify with");
        var algorithm = (RsaHashedKeyAlgorithm)key.Algorithm;
        var padding = SignaturePadding(parameters, algorithm.Hash);
        try
        {
            using var rsa = ((RsaKeyMaterial)key.Material).Create();
            return rsa.VerifyData(message, signature, CryptoAlgorithms.HashName(algorithm.Hash), padding);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public static byte[] Encrypt(RsaOaepParams parameters, WebCryptoKey key, byte[] plaintext)
    {
        RequireType(key, KeyType.Public, "encrypt with");
        var padding = OaepPadding(parameters, (RsaHashedKeyAlgorithm)key.Algorithm);
        try
        {
            using var rsa = ((RsaKeyMaterial)key.Material).Create();
            return rsa.Encrypt(plaintext, padding);
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.OperationError("RSA-OAEP encryption failed: " + ex.Message);
        }
    }

    public static byte[] Decrypt(RsaOaepParams parameters, WebCryptoKey key, byte[] ciphertext)
    {
        RequireType(key, KeyType.Private, "decrypt with");
        var padding = OaepPadding(parameters, (RsaHashedKeyAlgorithm)key.Algorithm);
        try
        {
            using var rsa = ((RsaKeyMaterial)key.Material).Create();
            return rsa.Decrypt(ciphertext, padding);
        }
        catch (CryptographicException)
        {
            throw WebCryptoException.OperationError("RSA-OAEP decryption failed.");
        }
    }

    private static RSASignaturePadding SignaturePadding(SignatureParams parameters, DigestAlgorithm hash) => parameters switch
    {
        RsassaPkcs1Params => RSASignaturePadding.Pkcs1,

        // RSASignaturePadding.Pss fixes the salt length to the digest length.
        RsaPssParams pss when pss.SaltLength == CryptoAlgorithms.OutputBytes(hash) => RSASignaturePadding.Pss,
        RsaPssParams => throw WebCryptoException.NotSupportedError(
            $"RSA-PSS supports only a saltLength equal to the {CryptoAlgorithms.Name(hash)} output length ({CryptoAlgorithms.OutputBytes(hash)})."),
        _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
    };

    private static RSAEncryptionPadding OaepPadding(RsaOaepParams parameters, RsaHashedKeyAlgorithm algorithm) =>
        parameters.Label is { Length: > 0 }
            ? throw WebCryptoException.NotSupportedError("RSA-OAEP supports only an empty label.")
            : RSAEncryptionPadding.CreateOaep(CryptoAlgorithms.HashName(algorithm.Hash));

    private static void RequireType(WebCryptoKey key, KeyType type, string action)
    {
        if (key.Type != type)
        {
            throw WebCryptoException.InvalidAccessError($"Cannot {action} a {key.Type.ToString().ToLowerInvariant()} RSA key.");
        }
    }

    private static RSAParameters ImportDer(byte[] der, Func<RSA, byte[], int> import, bool includePrivate)
    {
        try
        {
            using var rsa = RSA.Create();
            if (import(rsa, der) != der.Length)
            {
                throw WebCryptoException.DataError("The key data has trailing bytes.");
            }

            return RequireConsistent(rsa.ExportParameters(includePrivate));
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.DataError("The RSA key data is invalid: " + ex.Message);
        }
    }

    // Platform imports accept a private key whose CRT members disagree with n, e and d.
    private static RSAParameters RequireConsistent(RSAParameters key)
    {
        if (key.D is null)
        {
            return key;
        }

        static BigInteger Int(byte[]? value) => new(value, isUnsigned: true, isBigEndian: true);
        var (n, e, d, p, q) = (Int(key.Modulus), Int(key.Exponent), Int(key.D), Int(key.P), Int(key.Q));
        var consistent = p > 1 && q > 1 && p * q == n
            && d % (p - 1) == Int(key.DP) && d % (q - 1) == Int(key.DQ)
            && Int(key.InverseQ) * q % p == 1
            && e * d % ((p - 1) * (q - 1) / BigInteger.GreatestCommonDivisor(p - 1, q - 1)) == 1;
        return consistent ? key : throw WebCryptoException.DataError("The RSA private key members are inconsistent.");
    }

    private static KeyMaterialResult ImportJwk(RsaHashedImportParams parameters, JsonWebKey jwk, bool extractable, KeyUsages usages)
    {
        var scheme = parameters.Scheme;
        var isPrivate = jwk.D is not null;
        KeyChecks.RequireUsages(usages, isPrivate ? PrivateUsages(scheme) : PublicUsages(scheme), CryptoAlgorithms.Name(scheme));
        KeyChecks.RequireKty(jwk, "RSA");
        KeyChecks.CheckJwkUse(jwk, usages, extractable, scheme == CryptoAlgorithm.RsaOaep ? "enc" : "sig");
        if (jwk.Alg is { } alg)
        {
            var hash = AlgHash(scheme, alg) ?? throw WebCryptoException.DataError($"The JWK alg member \"{alg}\" does not apply to {CryptoAlgorithms.Name(scheme)}.");
            if (hash != parameters.Hash)
            {
                throw WebCryptoException.DataError("The JWK alg member does not match the hash.");
            }
        }

        var modulus = Strip(JsonWebKey.DecodeBase64Url(jwk.N, "n"));
        var exponent = Strip(JsonWebKey.DecodeBase64Url(jwk.E, "e"));
        if (modulus.Length == 0 || exponent.Length == 0)
        {
            throw WebCryptoException.DataError("The JWK n and e members must be non-zero.");
        }

        var rsaParameters = new RSAParameters { Modulus = modulus, Exponent = exponent };
        if (isPrivate)
        {
            if (jwk.Oth is not null)
            {
                throw WebCryptoException.DataError("Multi-prime RSA keys are not supported.");
            }

            var half = (modulus.Length + 1) / 2;
            rsaParameters.D = Pad(JsonWebKey.DecodeBase64Url(jwk.D, "d"), modulus.Length);
            rsaParameters.P = Pad(JsonWebKey.DecodeBase64Url(jwk.P, "p"), half);
            rsaParameters.Q = Pad(JsonWebKey.DecodeBase64Url(jwk.Q, "q"), half);
            rsaParameters.DP = Pad(JsonWebKey.DecodeBase64Url(jwk.Dp, "dp"), half);
            rsaParameters.DQ = Pad(JsonWebKey.DecodeBase64Url(jwk.Dq, "dq"), half);
            rsaParameters.InverseQ = Pad(JsonWebKey.DecodeBase64Url(jwk.Qi, "qi"), half);
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportParameters(rsaParameters);
            rsaParameters = RequireConsistent(rsa.ExportParameters(isPrivate));
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.DataError("The RSA key is invalid: " + ex.Message);
        }

        return Result(parameters, isPrivate ? KeyType.Private : KeyType.Public, rsaParameters);
    }

    private static KeyMaterialResult Result(RsaHashedImportParams parameters, KeyType type, RSAParameters rsaParameters)
    {
        var modulus = Strip(rsaParameters.Modulus!);
        var bits = (modulus.Length * 8) - BitOperations.LeadingZeroCount((uint)modulus[0]) + 24;
        var algorithm = new RsaHashedKeyAlgorithm(parameters.Scheme, bits, Strip(rsaParameters.Exponent!), parameters.Hash);
        return new KeyMaterialResult(type, algorithm, new RsaKeyMaterial(rsaParameters));
    }

    private static RSAParameters PublicPart(RSAParameters full) => new() { Modulus = full.Modulus, Exponent = full.Exponent };

    private static DigestAlgorithm? AlgHash(CryptoAlgorithm scheme, string alg) => (scheme, alg) switch
    {
        (CryptoAlgorithm.RsassaPkcs1V15, "RS1") or (CryptoAlgorithm.RsaPss, "PS1") or (CryptoAlgorithm.RsaOaep, "RSA-OAEP") => DigestAlgorithm.Sha1,
        (CryptoAlgorithm.RsassaPkcs1V15, "RS256") or (CryptoAlgorithm.RsaPss, "PS256") or (CryptoAlgorithm.RsaOaep, "RSA-OAEP-256") => DigestAlgorithm.Sha256,
        (CryptoAlgorithm.RsassaPkcs1V15, "RS384") or (CryptoAlgorithm.RsaPss, "PS384") or (CryptoAlgorithm.RsaOaep, "RSA-OAEP-384") => DigestAlgorithm.Sha384,
        (CryptoAlgorithm.RsassaPkcs1V15, "RS512") or (CryptoAlgorithm.RsaPss, "PS512") or (CryptoAlgorithm.RsaOaep, "RSA-OAEP-512") => DigestAlgorithm.Sha512,
        _ => null,
    };

    private static string JwkAlg(CryptoAlgorithm scheme, DigestAlgorithm hash) => (scheme, hash) switch
    {
        (CryptoAlgorithm.RsaOaep, DigestAlgorithm.Sha1) => "RSA-OAEP",
        (CryptoAlgorithm.RsaOaep, _) => "RSA-OAEP-" + CryptoAlgorithms.Name(hash)[4..],
        (CryptoAlgorithm.RsaPss, DigestAlgorithm.Sha1) => "PS1",
        (CryptoAlgorithm.RsaPss, _) => "PS" + CryptoAlgorithms.Name(hash)[4..],
        (_, DigestAlgorithm.Sha1) => "RS1",
        _ => "RS" + CryptoAlgorithms.Name(hash)[4..],
    };

    private static string UInt(byte[] value) => JsonWebKey.EncodeBase64Url(Strip(value));

    private static byte[] Strip(byte[] value)
    {
        var start = 0;
        while (start < value.Length - 1 && value[start] == 0)
        {
            start++;
        }

        return value.Length == 1 && value[0] == 0 ? [] : value[start..];
    }

    private static byte[] Pad(byte[] value, int length)
    {
        var stripped = Strip(value);
        if (stripped.Length > length)
        {
            throw WebCryptoException.DataError("A JWK RSA member is longer than the modulus allows.");
        }

        var padded = new byte[length];
        stripped.CopyTo(padded, length - stripped.Length);
        return padded;
    }
}
