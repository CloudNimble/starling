// SPDX-License-Identifier: Apache-2.0
using System.Collections.Frozen;
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>The operations of Web Crypto §18.2.2 that select an algorithm by name.</summary>
public enum CryptoOperation
{
    Unknown,
    Encrypt,
    Decrypt,
    Sign,
    Verify,
    Digest,
    GenerateKey,
    DeriveBits,
    ImportKey,
    WrapKey,
    UnwrapKey,
    GetKeyLength,
}

/// <summary>The algorithms Starling registers. Ed25519 and X25519 are absent:
/// the .NET base class library has no managed implementation of them.</summary>
public enum CryptoAlgorithm
{
    Unknown,
    RsassaPkcs1V15,
    RsaPss,
    RsaOaep,
    Ecdsa,
    Ecdh,
    AesCtr,
    AesCbc,
    AesGcm,
    AesKw,
    Hmac,
    Sha1,
    Sha256,
    Sha384,
    Sha512,
    Hkdf,
    Pbkdf2,
}

public enum DigestAlgorithm
{
    Unknown,
    Sha1,
    Sha256,
    Sha384,
    Sha512,
}

public enum KeyType
{
    Unknown,
    Public,
    Private,
    Secret,
}

/// <summary>Key usages. The bit order is the order of the recognized key usage
/// values (§13), so a set enumerates in the order a usage intersection lists.</summary>
[Flags]
public enum KeyUsages
{
    None = 0,
    Encrypt = 1 << 0,
    Decrypt = 1 << 1,
    Sign = 1 << 2,
    Verify = 1 << 3,
    DeriveKey = 1 << 4,
    DeriveBits = 1 << 5,
    WrapKey = 1 << 6,
    UnwrapKey = 1 << 7,
}

public enum KeyFormat
{
    Unknown,
    Raw,
    Spki,
    Pkcs8,
    Jwk,
}

public static class CryptoAlgorithms
{
    private static readonly FrozenDictionary<CryptoOperation, CryptoAlgorithm[]> Registered =
        new Dictionary<CryptoOperation, CryptoAlgorithm[]>
        {
            [CryptoOperation.Encrypt] = [CryptoAlgorithm.RsaOaep, CryptoAlgorithm.AesCtr, CryptoAlgorithm.AesCbc, CryptoAlgorithm.AesGcm],
            [CryptoOperation.Decrypt] = [CryptoAlgorithm.RsaOaep, CryptoAlgorithm.AesCtr, CryptoAlgorithm.AesCbc, CryptoAlgorithm.AesGcm],
            [CryptoOperation.Sign] = [CryptoAlgorithm.RsassaPkcs1V15, CryptoAlgorithm.RsaPss, CryptoAlgorithm.Ecdsa, CryptoAlgorithm.Hmac],
            [CryptoOperation.Verify] = [CryptoAlgorithm.RsassaPkcs1V15, CryptoAlgorithm.RsaPss, CryptoAlgorithm.Ecdsa, CryptoAlgorithm.Hmac],
            [CryptoOperation.Digest] = [CryptoAlgorithm.Sha1, CryptoAlgorithm.Sha256, CryptoAlgorithm.Sha384, CryptoAlgorithm.Sha512],
            [CryptoOperation.GenerateKey] =
            [
                CryptoAlgorithm.RsassaPkcs1V15, CryptoAlgorithm.RsaPss, CryptoAlgorithm.RsaOaep, CryptoAlgorithm.Ecdsa, CryptoAlgorithm.Ecdh,
                CryptoAlgorithm.AesCtr, CryptoAlgorithm.AesCbc, CryptoAlgorithm.AesGcm, CryptoAlgorithm.AesKw, CryptoAlgorithm.Hmac,
            ],
            [CryptoOperation.DeriveBits] = [CryptoAlgorithm.Ecdh, CryptoAlgorithm.Hkdf, CryptoAlgorithm.Pbkdf2],
            [CryptoOperation.ImportKey] =
            [
                CryptoAlgorithm.RsassaPkcs1V15, CryptoAlgorithm.RsaPss, CryptoAlgorithm.RsaOaep, CryptoAlgorithm.Ecdsa, CryptoAlgorithm.Ecdh,
                CryptoAlgorithm.AesCtr, CryptoAlgorithm.AesCbc, CryptoAlgorithm.AesGcm, CryptoAlgorithm.AesKw, CryptoAlgorithm.Hmac,
                CryptoAlgorithm.Hkdf, CryptoAlgorithm.Pbkdf2,
            ],
            [CryptoOperation.WrapKey] = [CryptoAlgorithm.AesKw],
            [CryptoOperation.UnwrapKey] = [CryptoAlgorithm.AesKw],
            [CryptoOperation.GetKeyLength] =
            [
                CryptoAlgorithm.AesCtr, CryptoAlgorithm.AesCbc, CryptoAlgorithm.AesGcm, CryptoAlgorithm.AesKw, CryptoAlgorithm.Hmac,
                CryptoAlgorithm.Hkdf, CryptoAlgorithm.Pbkdf2,
            ],
        }.ToFrozenDictionary();

    private static readonly (KeyUsages Usage, string Name)[] UsageNames =
    [
        (KeyUsages.Encrypt, "encrypt"),
        (KeyUsages.Decrypt, "decrypt"),
        (KeyUsages.Sign, "sign"),
        (KeyUsages.Verify, "verify"),
        (KeyUsages.DeriveKey, "deriveKey"),
        (KeyUsages.DeriveBits, "deriveBits"),
        (KeyUsages.WrapKey, "wrapKey"),
        (KeyUsages.UnwrapKey, "unwrapKey"),
    ];

    /// <summary>§18.4.4: the registered algorithm for <paramref name="operation"/>
    /// whose recognized name matches <paramref name="name"/> case-insensitively.</summary>
    public static bool TryGetRegistered(CryptoOperation operation, string name, out CryptoAlgorithm algorithm)
    {
        if (Registered.TryGetValue(operation, out var candidates))
        {
            foreach (var candidate in candidates)
            {
                if (string.Equals(Name(candidate), name, StringComparison.OrdinalIgnoreCase))
                {
                    algorithm = candidate;
                    return true;
                }
            }
        }

        algorithm = CryptoAlgorithm.Unknown;
        return false;
    }

    public static string Name(CryptoAlgorithm algorithm) => algorithm switch
    {
        CryptoAlgorithm.RsassaPkcs1V15 => "RSASSA-PKCS1-v1_5",
        CryptoAlgorithm.RsaPss => "RSA-PSS",
        CryptoAlgorithm.RsaOaep => "RSA-OAEP",
        CryptoAlgorithm.Ecdsa => "ECDSA",
        CryptoAlgorithm.Ecdh => "ECDH",
        CryptoAlgorithm.AesCtr => "AES-CTR",
        CryptoAlgorithm.AesCbc => "AES-CBC",
        CryptoAlgorithm.AesGcm => "AES-GCM",
        CryptoAlgorithm.AesKw => "AES-KW",
        CryptoAlgorithm.Hmac => "HMAC",
        CryptoAlgorithm.Sha1 => "SHA-1",
        CryptoAlgorithm.Sha256 => "SHA-256",
        CryptoAlgorithm.Sha384 => "SHA-384",
        CryptoAlgorithm.Sha512 => "SHA-512",
        CryptoAlgorithm.Hkdf => "HKDF",
        CryptoAlgorithm.Pbkdf2 => "PBKDF2",
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
    };

    public static DigestAlgorithm ToDigest(CryptoAlgorithm algorithm) => algorithm switch
    {
        CryptoAlgorithm.Sha1 => DigestAlgorithm.Sha1,
        CryptoAlgorithm.Sha256 => DigestAlgorithm.Sha256,
        CryptoAlgorithm.Sha384 => DigestAlgorithm.Sha384,
        CryptoAlgorithm.Sha512 => DigestAlgorithm.Sha512,
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
    };

    public static string Name(DigestAlgorithm digest) => digest switch
    {
        DigestAlgorithm.Sha1 => "SHA-1",
        DigestAlgorithm.Sha256 => "SHA-256",
        DigestAlgorithm.Sha384 => "SHA-384",
        DigestAlgorithm.Sha512 => "SHA-512",
        _ => throw new ArgumentOutOfRangeException(nameof(digest)),
    };

    public static bool TryParseUsage(string name, out KeyUsages usage)
    {
        foreach (var (candidate, candidateName) in UsageNames)
        {
            if (candidateName == name)
            {
                usage = candidate;
                return true;
            }
        }

        usage = KeyUsages.None;
        return false;
    }

    /// <summary>The usage names in the order of the recognized key usage values.</summary>
    public static IReadOnlyList<string> UsageList(KeyUsages usages)
    {
        var names = new List<string>(8);
        foreach (var (usage, name) in UsageNames)
        {
            if ((usages & usage) != 0)
            {
                names.Add(name);
            }
        }

        return names;
    }

    public static bool TryParseFormat(string name, out KeyFormat format)
    {
        format = name switch
        {
            "raw" => KeyFormat.Raw,
            "spki" => KeyFormat.Spki,
            "pkcs8" => KeyFormat.Pkcs8,
            "jwk" => KeyFormat.Jwk,
            _ => KeyFormat.Unknown,
        };
        return format != KeyFormat.Unknown;
    }

    internal static HashAlgorithmName HashName(DigestAlgorithm digest) => digest switch
    {
        DigestAlgorithm.Sha1 => HashAlgorithmName.SHA1,
        DigestAlgorithm.Sha256 => HashAlgorithmName.SHA256,
        DigestAlgorithm.Sha384 => HashAlgorithmName.SHA384,
        DigestAlgorithm.Sha512 => HashAlgorithmName.SHA512,
        _ => throw new ArgumentOutOfRangeException(nameof(digest)),
    };

    internal static int OutputBytes(DigestAlgorithm digest) => digest switch
    {
        DigestAlgorithm.Sha1 => 20,
        DigestAlgorithm.Sha256 => 32,
        DigestAlgorithm.Sha384 => 48,
        DigestAlgorithm.Sha512 => 64,
        _ => throw new ArgumentOutOfRangeException(nameof(digest)),
    };

    /// <summary>The block size in bits (NIST SP 800-224 Table 2).</summary>
    internal static int BlockBits(DigestAlgorithm digest) => digest switch
    {
        DigestAlgorithm.Sha1 or DigestAlgorithm.Sha256 => 512,
        DigestAlgorithm.Sha384 or DigestAlgorithm.Sha512 => 1024,
        _ => throw new ArgumentOutOfRangeException(nameof(digest)),
    };
}
