// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Crypto;

// Normalized algorithms (§18.4.4). The binding converts the script dictionary
// and copies BufferSource members; each type holds only its algorithm's members.

/// <summary>Parameters of encrypt, decrypt, wrapKey and unwrapKey.</summary>
public abstract record CipherParams(CryptoAlgorithm Algorithm);

public sealed record AesCbcParams(byte[] Iv) : CipherParams(CryptoAlgorithm.AesCbc);

/// <summary><paramref name="Length"/> is the counter width in bits.</summary>
public sealed record AesCtrParams(byte[] Counter, int Length) : CipherParams(CryptoAlgorithm.AesCtr);

/// <summary>A null <paramref name="AdditionalData"/> or <paramref name="TagLength"/> is absent.</summary>
public sealed record AesGcmParams(byte[] Iv, byte[]? AdditionalData, int? TagLength) : CipherParams(CryptoAlgorithm.AesGcm);

/// <summary>A null <paramref name="Label"/> is absent.</summary>
public sealed record RsaOaepParams(byte[]? Label) : CipherParams(CryptoAlgorithm.RsaOaep);

public sealed record AesKwParams() : CipherParams(CryptoAlgorithm.AesKw);

/// <summary>Parameters of sign and verify.</summary>
public abstract record SignatureParams(CryptoAlgorithm Algorithm);

public sealed record HmacSignatureParams() : SignatureParams(CryptoAlgorithm.Hmac);

public sealed record RsassaPkcs1Params() : SignatureParams(CryptoAlgorithm.RsassaPkcs1V15);

/// <summary><paramref name="SaltLength"/> is in bytes.</summary>
public sealed record RsaPssParams(uint SaltLength) : SignatureParams(CryptoAlgorithm.RsaPss);

public sealed record EcdsaParams(DigestAlgorithm Hash) : SignatureParams(CryptoAlgorithm.Ecdsa);

/// <summary>Parameters of generateKey.</summary>
public abstract record KeyGenParams(CryptoAlgorithm Algorithm);

public sealed record AesKeyGenParams(CryptoAlgorithm Mode, int Length) : KeyGenParams(Mode);

/// <summary>A null <paramref name="Length"/> is absent.</summary>
public sealed record HmacKeyGenParams(DigestAlgorithm Hash, uint? Length) : KeyGenParams(CryptoAlgorithm.Hmac);

/// <summary><paramref name="PublicExponent"/> is a big-endian unsigned integer.</summary>
public sealed record RsaHashedKeyGenParams(CryptoAlgorithm Scheme, uint ModulusLength, byte[] PublicExponent, DigestAlgorithm Hash)
    : KeyGenParams(Scheme);

public sealed record EcKeyGenParams(CryptoAlgorithm Scheme, string NamedCurve) : KeyGenParams(Scheme);

/// <summary>Parameters of importKey.</summary>
public abstract record ImportParams(CryptoAlgorithm Algorithm);

/// <summary>AES, HKDF and PBKDF2 import with no parameters.</summary>
public sealed record PlainImportParams(CryptoAlgorithm Name) : ImportParams(Name);

/// <summary>A null <paramref name="Length"/> is absent.</summary>
public sealed record HmacImportParams(DigestAlgorithm Hash, uint? Length) : ImportParams(CryptoAlgorithm.Hmac);

public sealed record RsaHashedImportParams(CryptoAlgorithm Scheme, DigestAlgorithm Hash) : ImportParams(Scheme);

public sealed record EcKeyImportParams(CryptoAlgorithm Scheme, string NamedCurve) : ImportParams(Scheme);

/// <summary>Parameters of deriveBits.</summary>
public abstract record DeriveParams(CryptoAlgorithm Algorithm);

public sealed record EcdhKeyDeriveParams(WebCryptoKey Public) : DeriveParams(CryptoAlgorithm.Ecdh);

public sealed record HkdfParams(DigestAlgorithm Hash, byte[] Salt, byte[] Info) : DeriveParams(CryptoAlgorithm.Hkdf);

public sealed record Pbkdf2Params(DigestAlgorithm Hash, byte[] Salt, uint Iterations) : DeriveParams(CryptoAlgorithm.Pbkdf2);

/// <summary>Parameters of the "get key length" operation.</summary>
public abstract record KeyLengthParams(CryptoAlgorithm Algorithm);

public sealed record AesDerivedKeyParams(CryptoAlgorithm Mode, int Length) : KeyLengthParams(Mode);

/// <summary>A null <paramref name="Length"/> is absent.</summary>
public sealed record HmacKeyLengthParams(DigestAlgorithm Hash, uint? Length) : KeyLengthParams(CryptoAlgorithm.Hmac);

public sealed record KdfKeyLengthParams(CryptoAlgorithm Name) : KeyLengthParams(Name);
