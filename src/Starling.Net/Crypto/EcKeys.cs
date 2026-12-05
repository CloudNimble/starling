// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>ECDSA and ECDH on the NIST prime curves (§23, §24).</summary>
internal static class EcKeys
{
    public static string CurveName(NamedCurve curve) => curve switch
    {
        NamedCurve.P256 => "P-256",
        NamedCurve.P384 => "P-384",
        NamedCurve.P521 => "P-521",
        _ => throw new ArgumentOutOfRangeException(nameof(curve)),
    };

    public static KeyUsages PublicUsages(CryptoAlgorithm scheme) =>
        scheme == CryptoAlgorithm.Ecdsa ? KeyUsages.Verify : KeyUsages.None;

    public static KeyUsages PrivateUsages(CryptoAlgorithm scheme) =>
        scheme == CryptoAlgorithm.Ecdsa ? KeyUsages.Sign : KeyUsages.DeriveKey | KeyUsages.DeriveBits;

    public static (KeyMaterialResult Public, KeyMaterialResult Private) Generate(EcKeyGenParams parameters, KeyUsages usages)
    {
        var scheme = parameters.Scheme;
        KeyChecks.RequireUsages(usages, PublicUsages(scheme) | PrivateUsages(scheme), CryptoAlgorithms.Name(scheme));
        var curve = ParseCurve(parameters.NamedCurve);
        ECParameters full;
        try
        {
            using var ecdsa = ECDsa.Create(Curve(curve));
            full = ecdsa.ExportParameters(includePrivateParameters: true);
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.OperationError("EC key generation failed: " + ex.Message);
        }

        var algorithm = new EcKeyAlgorithm(scheme, curve);
        return (
            new KeyMaterialResult(KeyType.Public, algorithm, new EcKeyMaterial(PublicPart(full))),
            new KeyMaterialResult(KeyType.Private, algorithm, new EcKeyMaterial(full)));
    }

    public static KeyMaterialResult Import(EcKeyImportParams parameters, KeyFormat format, KeyData data, bool extractable, KeyUsages usages)
    {
        var scheme = parameters.Scheme;
        var name = CryptoAlgorithms.Name(scheme);
        var curve = ParseCurve(parameters.NamedCurve);
        switch (format, data)
        {
            case (KeyFormat.Spki, KeyData.Bytes spki):
                RequirePublicUsages(scheme, usages);
                return Result(scheme, curve, KeyType.Public, ImportDer(spki.Data, curve, static (ec, bytes) =>
                {
                    ec.ImportSubjectPublicKeyInfo(bytes, out var read);
                    return read;
                }, includePrivate: false));
            case (KeyFormat.Pkcs8, KeyData.Bytes pkcs8):
                KeyChecks.RequireUsages(usages, PrivateUsages(scheme), name);
                return Result(scheme, curve, KeyType.Private, ImportDer(pkcs8.Data, curve, static (ec, bytes) =>
                {
                    ec.ImportPkcs8PrivateKey(bytes, out var read);
                    return read;
                }, includePrivate: true));
            case (KeyFormat.Jwk, KeyData.Jwk { Key: var jwk }):
                return ImportJwk(scheme, curve, jwk, extractable, usages);
            case (KeyFormat.Jwk, _):
                throw WebCryptoException.DataError("The key data is not a JWK.");
            case (KeyFormat.Raw, KeyData.Bytes raw):
                RequirePublicUsages(scheme, usages);
                return Result(scheme, curve, KeyType.Public, Validate(DecodePoint(raw.Data, curve), curve, includePrivate: false));
            default:
                throw WebCryptoException.NotSupportedError($"{name} keys cannot be imported as {format}.");
        }
    }

    public static ExportedKey Export(WebCryptoKey key, KeyFormat format)
    {
        var parameters = ((EcKeyMaterial)key.Material).Parameters;
        var algorithm = (EcKeyAlgorithm)key.Algorithm;
        switch (format)
        {
            case KeyFormat.Spki:
                RequireType(key, KeyType.Public, "spki");
                using (var ec = ECDsa.Create(parameters))
                {
                    return new ExportedKey.Bytes(ec.ExportSubjectPublicKeyInfo());
                }
            case KeyFormat.Pkcs8:
                RequireType(key, KeyType.Private, "pkcs8");
                using (var ec = ECDsa.Create(parameters))
                {
                    return new ExportedKey.Bytes(ec.ExportPkcs8PrivateKey());
                }
            case KeyFormat.Jwk:
                return new ExportedKey.Jwk(new JsonWebKey
                {
                    Kty = "EC",
                    Crv = algorithm.NamedCurve,
                    X = JsonWebKey.EncodeBase64Url(parameters.Q.X!),
                    Y = JsonWebKey.EncodeBase64Url(parameters.Q.Y!),
                    D = key.Type == KeyType.Private ? JsonWebKey.EncodeBase64Url(parameters.D!) : null,
                    KeyOps = CryptoAlgorithms.UsageList(key.Usages),
                    Ext = key.Extractable,
                });
            case KeyFormat.Raw:
                RequireType(key, KeyType.Public, "raw");
                return new ExportedKey.Bytes([0x04, .. parameters.Q.X!, .. parameters.Q.Y!]);
            default:
                throw WebCryptoException.NotSupportedError($"{algorithm.Name} keys cannot be exported as {format}.");
        }
    }

    public static byte[] Sign(EcdsaParams parameters, WebCryptoKey key, byte[] message)
    {
        if (key.Type != KeyType.Private)
        {
            throw WebCryptoException.InvalidAccessError("ECDSA signs with a private key.");
        }

        try
        {
            using var ecdsa = ECDsa.Create(((EcKeyMaterial)key.Material).Parameters);
            return ecdsa.SignData(message, CryptoAlgorithms.HashName(parameters.Hash), DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.OperationError("ECDSA signing failed: " + ex.Message);
        }
    }

    public static bool Verify(EcdsaParams parameters, WebCryptoKey key, byte[] signature, byte[] message)
    {
        if (key.Type != KeyType.Public)
        {
            throw WebCryptoException.InvalidAccessError("ECDSA verifies with a public key.");
        }

        var curve = ((EcKeyAlgorithm)key.Algorithm).Curve;
        if (signature.Length != 2 * FieldBytes(curve))
        {
            return false;
        }

        try
        {
            using var ecdsa = ECDsa.Create(((EcKeyMaterial)key.Material).Parameters);
            return ecdsa.VerifyData(message, signature, CryptoAlgorithms.HashName(parameters.Hash), DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>§24.4.2 Derive Bits. A null <paramref name="length"/> takes the whole secret.</summary>
    public static byte[] DeriveBits(EcdhKeyDeriveParams parameters, WebCryptoKey key, uint? length)
    {
        var publicKey = parameters.Public;
        if (publicKey.Type != KeyType.Public)
        {
            throw WebCryptoException.InvalidAccessError("The public member must be a public key.");
        }

        if (publicKey.Algorithm.Algorithm != CryptoAlgorithm.Ecdh)
        {
            throw WebCryptoException.InvalidAccessError("The public member must be an ECDH key.");
        }

        var publicCurve = ((EcKeyAlgorithm)publicKey.Algorithm).Curve;
        if (length is { } requested && requested > FieldBytes(publicCurve) * 8)
        {
            throw WebCryptoException.OperationError("The length exceeds the shared secret.");
        }

        if (key.Type != KeyType.Private)
        {
            throw WebCryptoException.InvalidAccessError("ECDH derives bits with a private key.");
        }

        if (publicCurve != ((EcKeyAlgorithm)key.Algorithm).Curve)
        {
            throw WebCryptoException.InvalidAccessError("The public key uses a different curve.");
        }

        byte[] secret;
        try
        {
            using var mine = ECDiffieHellman.Create(((EcKeyMaterial)key.Material).Parameters);
            using var theirs = ECDiffieHellman.Create(((EcKeyMaterial)publicKey.Material).Parameters);
            secret = mine.DeriveRawSecretAgreement(theirs.PublicKey);
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.OperationError("ECDH failed: " + ex.Message);
        }

        return length is { } bits ? Truncate(secret, bits) : secret;
    }

    internal static byte[] Truncate(byte[] secret, uint bits)
    {
        var bytes = (int)((bits + 7) / 8);
        var result = secret[..bytes];
        if (bits % 8 != 0)
        {
            result[^1] &= (byte)(0xFF << (int)(8 - (bits % 8)));
        }

        return result;
    }

    private static void RequirePublicUsages(CryptoAlgorithm scheme, KeyUsages usages)
    {
        if (scheme == CryptoAlgorithm.Ecdh && usages != KeyUsages.None)
        {
            throw WebCryptoException.SyntaxError("ECDH public keys have no usages.");
        }

        KeyChecks.RequireUsages(usages, PublicUsages(scheme), CryptoAlgorithms.Name(scheme));
    }

    private static NamedCurve ParseCurve(string name) => name switch
    {
        "P-256" => NamedCurve.P256,
        "P-384" => NamedCurve.P384,
        "P-521" => NamedCurve.P521,
        _ => throw WebCryptoException.NotSupportedError($"The named curve \"{name}\" is not supported."),
    };

    private static ECCurve Curve(NamedCurve curve) => curve switch
    {
        NamedCurve.P256 => ECCurve.NamedCurves.nistP256,
        NamedCurve.P384 => ECCurve.NamedCurves.nistP384,
        NamedCurve.P521 => ECCurve.NamedCurves.nistP521,
        _ => throw new ArgumentOutOfRangeException(nameof(curve)),
    };

    private static string Oid(NamedCurve curve) => curve switch
    {
        NamedCurve.P256 => "1.2.840.10045.3.1.7",
        NamedCurve.P384 => "1.3.132.0.34",
        NamedCurve.P521 => "1.3.132.0.35",
        _ => throw new ArgumentOutOfRangeException(nameof(curve)),
    };

    private static int FieldBytes(NamedCurve curve) => curve switch
    {
        NamedCurve.P256 => 32,
        NamedCurve.P384 => 48,
        NamedCurve.P521 => 66,
        _ => throw new ArgumentOutOfRangeException(nameof(curve)),
    };

    private static void RequireType(WebCryptoKey key, KeyType type, string format)
    {
        if (key.Type != type)
        {
            throw WebCryptoException.InvalidAccessError($"A {key.Type.ToString().ToLowerInvariant()} EC key cannot be exported as {format}.");
        }
    }

    private static ECParameters ImportDer(byte[] der, NamedCurve curve, Func<ECDsa, byte[], int> import, bool includePrivate)
    {
        ECParameters parameters;
        try
        {
            using var ec = ECDsa.Create();
            if (import(ec, der) != der.Length)
            {
                throw WebCryptoException.DataError("The key data has trailing bytes.");
            }

            parameters = ec.ExportParameters(includePrivate);
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.DataError("The EC key data is invalid: " + ex.Message);
        }

        if (!parameters.Curve.IsNamed || parameters.Curve.Oid.Value != Oid(curve))
        {
            throw WebCryptoException.DataError($"The key is not on the curve {CurveName(curve)}.");
        }

        return parameters;
    }

    private static KeyMaterialResult ImportJwk(CryptoAlgorithm scheme, NamedCurve curve, JsonWebKey jwk, bool extractable, KeyUsages usages)
    {
        var isPrivate = jwk.D is not null;
        if (isPrivate)
        {
            KeyChecks.RequireUsages(usages, PrivateUsages(scheme), CryptoAlgorithms.Name(scheme));
        }
        else
        {
            RequirePublicUsages(scheme, usages);
        }

        KeyChecks.RequireKty(jwk, "EC");
        KeyChecks.CheckJwkUse(jwk, usages, extractable, scheme == CryptoAlgorithm.Ecdsa ? "sig" : "enc");
        if (jwk.Crv != CurveName(curve))
        {
            throw WebCryptoException.DataError($"The JWK crv member must be \"{CurveName(curve)}\".");
        }

        if (scheme == CryptoAlgorithm.Ecdsa && jwk.Alg is { } alg)
        {
            var algCurve = alg switch
            {
                "ES256" => NamedCurve.P256,
                "ES384" => NamedCurve.P384,
                "ES512" => NamedCurve.P521,
                _ => throw WebCryptoException.DataError($"The JWK alg member \"{alg}\" does not apply to ECDSA."),
            };
            if (algCurve != curve)
            {
                throw WebCryptoException.DataError("The JWK alg member does not match the curve.");
            }
        }

        var size = FieldBytes(curve);
        var parameters = new ECParameters
        {
            Curve = Curve(curve),
            Q = new ECPoint { X = Exact(JsonWebKey.DecodeBase64Url(jwk.X, "x"), size, "x"), Y = Exact(JsonWebKey.DecodeBase64Url(jwk.Y, "y"), size, "y") },
            D = isPrivate ? Exact(JsonWebKey.DecodeBase64Url(jwk.D, "d"), size, "d") : null,
        };
        return Result(scheme, curve, isPrivate ? KeyType.Private : KeyType.Public, Validate(parameters, curve, isPrivate));
    }

    private static byte[] Exact(byte[] value, int size, string member) =>
        value.Length == size ? value : throw WebCryptoException.DataError($"The JWK {member} member must be {size} bytes.");

    /// <summary>SEC 1 §2.3.4 for the uncompressed form. Compressed points are not supported.</summary>
    private static ECParameters DecodePoint(byte[] data, NamedCurve curve)
    {
        var size = FieldBytes(curve);
        if (data.Length != 1 + (2 * size) || data[0] != 0x04)
        {
            throw WebCryptoException.DataError("The raw EC public key must be an uncompressed point on the curve.");
        }

        return new ECParameters
        {
            Curve = Curve(curve),
            Q = new ECPoint { X = data[1..(1 + size)], Y = data[(1 + size)..] },
        };
    }

    /// <summary>The platform import rejects a point that is not on the curve.</summary>
    private static ECParameters Validate(ECParameters parameters, NamedCurve curve, bool includePrivate)
    {
        try
        {
            using var ec = ECDsa.Create(parameters);
            var exported = ec.ExportParameters(includePrivate);
            if (includePrivate)
            {
                // Platform imports accept a private scalar that does not produce the given point.
                using var derived = ECDsa.Create(new ECParameters { Curve = parameters.Curve, D = exported.D });
                var point = derived.ExportParameters(false).Q;
                if (!point.X.AsSpan().SequenceEqual(exported.Q.X) || !point.Y.AsSpan().SequenceEqual(exported.Q.Y))
                {
                    throw WebCryptoException.DataError($"The private key does not match the public point on {CurveName(curve)}.");
                }
            }

            return exported;
        }
        catch (CryptographicException ex)
        {
            throw WebCryptoException.DataError($"The key is not valid on {CurveName(curve)}: {ex.Message}");
        }
    }

    private static KeyMaterialResult Result(CryptoAlgorithm scheme, NamedCurve curve, KeyType type, ECParameters parameters) =>
        new(type, new EcKeyAlgorithm(scheme, curve), new EcKeyMaterial(parameters));

    private static ECParameters PublicPart(ECParameters full) => new() { Curve = full.Curve, Q = full.Q };
}
