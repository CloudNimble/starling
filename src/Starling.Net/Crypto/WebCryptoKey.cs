// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

public enum NamedCurve
{
    Unknown,
    P256,
    P384,
    P521,
}

/// <summary>The [[algorithm]] internal slot of a key (§20.7, §23.4, §27.5, §31.5).</summary>
public abstract class KeyAlgorithm
{
    private protected KeyAlgorithm(CryptoAlgorithm algorithm)
    {
        Algorithm = algorithm;
    }

    public CryptoAlgorithm Algorithm { get; }

    public string Name => CryptoAlgorithms.Name(Algorithm);
}

public sealed class AesKeyAlgorithm : KeyAlgorithm
{
    internal AesKeyAlgorithm(CryptoAlgorithm algorithm, int length) : base(algorithm)
    {
        if (algorithm is not (CryptoAlgorithm.AesCtr or CryptoAlgorithm.AesCbc or CryptoAlgorithm.AesGcm or CryptoAlgorithm.AesKw))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm));
        }

        Length = length;
    }

    /// <summary>The key length in bits: 128, 192 or 256.</summary>
    public int Length { get; }
}

public sealed class HmacKeyAlgorithm : KeyAlgorithm
{
    internal HmacKeyAlgorithm(DigestAlgorithm hash, int length) : base(CryptoAlgorithm.Hmac)
    {
        Hash = hash;
        Length = length;
    }

    public DigestAlgorithm Hash { get; }

    /// <summary>The key length in bits.</summary>
    public int Length { get; }
}

public sealed class RsaHashedKeyAlgorithm : KeyAlgorithm
{
    private readonly byte[] _publicExponent;

    internal RsaHashedKeyAlgorithm(CryptoAlgorithm algorithm, int modulusLength, byte[] publicExponent, DigestAlgorithm hash) : base(algorithm)
    {
        if (algorithm is not (CryptoAlgorithm.RsassaPkcs1V15 or CryptoAlgorithm.RsaPss or CryptoAlgorithm.RsaOaep))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm));
        }

        ModulusLength = modulusLength;
        _publicExponent = publicExponent;
        Hash = hash;
    }

    /// <summary>The modulus length in bits.</summary>
    public int ModulusLength { get; }

    /// <summary>The exponent as a big-endian unsigned integer.</summary>
    public ReadOnlySpan<byte> PublicExponent => _publicExponent;

    public DigestAlgorithm Hash { get; }
}

public sealed class EcKeyAlgorithm : KeyAlgorithm
{
    internal EcKeyAlgorithm(CryptoAlgorithm algorithm, NamedCurve curve) : base(algorithm)
    {
        if (algorithm is not (CryptoAlgorithm.Ecdsa or CryptoAlgorithm.Ecdh))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm));
        }

        Curve = curve;
    }

    public NamedCurve Curve { get; }

    public string NamedCurve => EcKeys.CurveName(Curve);
}

/// <summary>The plain <c>KeyAlgorithm</c> of an HKDF or PBKDF2 key.</summary>
public sealed class KdfKeyAlgorithm : KeyAlgorithm
{
    internal KdfKeyAlgorithm(CryptoAlgorithm algorithm) : base(algorithm)
    {
        if (algorithm is not (CryptoAlgorithm.Hkdf or CryptoAlgorithm.Pbkdf2))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm));
        }
    }
}

internal abstract class KeyMaterial;

internal sealed class SecretKeyMaterial(byte[] bytes) : KeyMaterial
{
    public byte[] Bytes { get; } = bytes;
}

/// <summary>An RSA key. A public key holds only the modulus and exponent.</summary>
internal sealed class RsaKeyMaterial(RSAParameters parameters) : KeyMaterial
{
    public RSAParameters Parameters { get; } = parameters;

    public RSA Create()
    {
        var rsa = RSA.Create();
        rsa.ImportParameters(Parameters);
        return rsa;
    }
}

/// <summary>An EC key. A public key has no <see cref="ECParameters.D"/>.</summary>
internal sealed class EcKeyMaterial(ECParameters parameters) : KeyMaterial
{
    public ECParameters Parameters { get; } = parameters;
}

/// <summary>A key and its algorithm as an import or generation produces it,
/// before the method sets [[extractable]] and [[usages]].</summary>
internal sealed record KeyMaterialResult(KeyType Type, KeyAlgorithm Algorithm, KeyMaterial Material);

/// <summary>The internal slots of a <c>CryptoKey</c> (§13). Instances are immutable.</summary>
public sealed class WebCryptoKey
{
    internal WebCryptoKey(KeyMaterialResult result, bool extractable, KeyUsages usages)
    {
        Type = result.Type;
        Algorithm = result.Algorithm;
        Material = result.Material;
        Extractable = extractable;
        Usages = usages;
    }

    public KeyType Type { get; }

    public bool Extractable { get; }

    public KeyAlgorithm Algorithm { get; }

    public KeyUsages Usages { get; }

    internal KeyMaterial Material { get; }

    /// <summary>A distinct key with the same slots, for structured deserialization.</summary>
    public WebCryptoKey Copy() => new(new KeyMaterialResult(Type, Algorithm, Material), Extractable, Usages);
}

/// <summary>The result of <c>generateKey</c>: one secret key or a key pair.</summary>
public abstract class GeneratedKey
{
    private protected GeneratedKey() { }

    public sealed class Secret(WebCryptoKey key) : GeneratedKey
    {
        public WebCryptoKey Key { get; } = key;
    }

    public sealed class Pair(WebCryptoKey publicKey, WebCryptoKey privateKey) : GeneratedKey
    {
        public WebCryptoKey PublicKey { get; } = publicKey;

        public WebCryptoKey PrivateKey { get; } = privateKey;
    }
}

/// <summary>The result of <c>exportKey</c>: bytes or a JWK.</summary>
public abstract class ExportedKey
{
    private protected ExportedKey() { }

    public sealed class Bytes(byte[] data) : ExportedKey
    {
        public byte[] Data { get; } = data;
    }

    public sealed class Jwk(JsonWebKey key) : ExportedKey
    {
        public JsonWebKey Key { get; } = key;
    }
}
