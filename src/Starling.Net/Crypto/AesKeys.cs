// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>AES-CTR, AES-CBC, AES-GCM and AES-KW (§27–§30).</summary>
internal static class AesKeys
{
    private const ulong KeyWrapIv = 0xA6A6A6A6A6A6A6A6;

    public static KeyUsages AllowedUsages(CryptoAlgorithm mode) =>
        mode == CryptoAlgorithm.AesKw
            ? KeyUsages.WrapKey | KeyUsages.UnwrapKey
            : KeyUsages.Encrypt | KeyUsages.Decrypt | KeyUsages.WrapKey | KeyUsages.UnwrapKey;

    public static KeyMaterialResult Generate(AesKeyGenParams parameters, KeyUsages usages)
    {
        KeyChecks.RequireUsages(usages, AllowedUsages(parameters.Mode), CryptoAlgorithms.Name(parameters.Mode));
        if (parameters.Length is not (128 or 192 or 256))
        {
            throw WebCryptoException.OperationError("The AES key length must be 128, 192 or 256 bits.");
        }

        return Result(parameters.Mode, RandomNumberGenerator.GetBytes(parameters.Length / 8));
    }

    public static KeyMaterialResult Import(CryptoAlgorithm mode, KeyFormat format, KeyData data, bool extractable, KeyUsages usages)
    {
        KeyChecks.RequireUsages(usages, AllowedUsages(mode), CryptoAlgorithms.Name(mode));
        byte[] bytes;
        switch (format, data)
        {
            case (KeyFormat.Raw, KeyData.Bytes raw):
                bytes = raw.Data;
                if (bytes.Length is not (16 or 24 or 32))
                {
                    throw WebCryptoException.DataError("The AES key length must be 128, 192 or 256 bits.");
                }

                break;
            case (KeyFormat.Jwk, KeyData.Jwk { Key: var jwk }):
                KeyChecks.RequireKty(jwk, "oct");
                bytes = JsonWebKey.DecodeBase64Url(jwk.K, "k");
                if (bytes.Length is not (16 or 24 or 32))
                {
                    throw WebCryptoException.DataError("The AES key length must be 128, 192 or 256 bits.");
                }

                if (jwk.Alg is { } alg && alg != JwkAlg(mode, bytes.Length * 8))
                {
                    throw WebCryptoException.DataError($"The JWK alg member must be \"{JwkAlg(mode, bytes.Length * 8)}\".");
                }

                KeyChecks.CheckJwkUse(jwk, usages, extractable, "enc");
                break;
            case (KeyFormat.Jwk, _):
                throw WebCryptoException.DataError("The key data is not a JWK.");
            default:
                throw WebCryptoException.NotSupportedError($"{CryptoAlgorithms.Name(mode)} keys cannot be imported as {format}.");
        }

        return Result(mode, bytes);
    }

    public static ExportedKey Export(WebCryptoKey key, KeyFormat format)
    {
        var bytes = ((SecretKeyMaterial)key.Material).Bytes;
        var algorithm = (AesKeyAlgorithm)key.Algorithm;
        return format switch
        {
            KeyFormat.Raw => new ExportedKey.Bytes(bytes.ToArray()),
            KeyFormat.Jwk => new ExportedKey.Jwk(new JsonWebKey
            {
                Kty = "oct",
                K = JsonWebKey.EncodeBase64Url(bytes),
                Alg = JwkAlg(algorithm.Algorithm, algorithm.Length),
                KeyOps = CryptoAlgorithms.UsageList(key.Usages),
                Ext = key.Extractable,
            }),
            _ => throw WebCryptoException.NotSupportedError($"{algorithm.Name} keys cannot be exported as {format}."),
        };
    }

    public static int KeyLength(AesDerivedKeyParams parameters) =>
        parameters.Length is 128 or 192 or 256
            ? parameters.Length
            : throw WebCryptoException.OperationError("The AES key length must be 128, 192 or 256 bits.");

    public static byte[] Encrypt(CipherParams parameters, WebCryptoKey key, byte[] plaintext)
    {
        var secret = ((SecretKeyMaterial)key.Material).Bytes;
        switch (parameters)
        {
            case AesCbcParams cbc:
                RequireIvLength(cbc.Iv, 16, "iv");
                using (var aes = Create(secret))
                {
                    return aes.EncryptCbc(plaintext, cbc.Iv, PaddingMode.PKCS7);
                }
            case AesCtrParams ctr:
                return Ctr(secret, ctr, plaintext);
            case AesGcmParams gcm:
                return GcmCipher.Encrypt(secret, gcm.Iv, gcm.AdditionalData ?? [], TagBytes(gcm.TagLength), plaintext);
            default:
                throw new ArgumentOutOfRangeException(nameof(parameters));
        }
    }

    public static byte[] Decrypt(CipherParams parameters, WebCryptoKey key, byte[] ciphertext)
    {
        var secret = ((SecretKeyMaterial)key.Material).Bytes;
        switch (parameters)
        {
            case AesCbcParams cbc:
                RequireIvLength(cbc.Iv, 16, "iv");
                if (ciphertext.Length == 0 || ciphertext.Length % 16 != 0)
                {
                    throw WebCryptoException.OperationError("The AES-CBC ciphertext length must be a non-zero multiple of 16 bytes.");
                }

                using (var aes = Create(secret))
                {
                    var padded = aes.DecryptCbc(ciphertext, cbc.Iv, PaddingMode.None);
                    int p = padded[^1];
                    var bad = p is 0 or > 16;
                    for (var i = 0; !bad && i < p; i++)
                    {
                        bad |= padded[padded.Length - 1 - i] != p;
                    }

                    return bad ? throw WebCryptoException.OperationError("The AES-CBC padding is invalid.") : padded[..^p];
                }
            case AesCtrParams ctr:
                return Ctr(secret, ctr, ciphertext);
            case AesGcmParams gcm:
                return GcmCipher.Decrypt(secret, gcm.Iv, gcm.AdditionalData ?? [], TagBytes(gcm.TagLength), ciphertext);
            default:
                throw new ArgumentOutOfRangeException(nameof(parameters));
        }
    }

    /// <summary>RFC 3394 §2.2.1 with the default initial value.</summary>
    public static byte[] Wrap(WebCryptoKey key, byte[] plaintext)
    {
        if (plaintext.Length % 8 != 0 || plaintext.Length < 16)
        {
            throw WebCryptoException.OperationError("AES-KW wraps a multiple of 8 bytes, at least 16.");
        }

        using var aes = Create(((SecretKeyMaterial)key.Material).Bytes);
        var n = plaintext.Length / 8;
        var a = KeyWrapIv;
        var r = plaintext.ToArray();
        Span<byte> block = stackalloc byte[16];
        Span<byte> output = stackalloc byte[16];
        for (var j = 0; j < 6; j++)
        {
            for (var i = 1; i <= n; i++)
            {
                BinaryPrimitives.WriteUInt64BigEndian(block, a);
                r.AsSpan((i - 1) * 8, 8).CopyTo(block[8..]);
                aes.EncryptEcb(block, output, PaddingMode.None);
                a = BinaryPrimitives.ReadUInt64BigEndian(output) ^ (ulong)((n * j) + i);
                output[8..].CopyTo(r.AsSpan((i - 1) * 8, 8));
            }
        }

        var result = new byte[plaintext.Length + 8];
        BinaryPrimitives.WriteUInt64BigEndian(result, a);
        r.CopyTo(result, 8);
        return result;
    }

    /// <summary>RFC 3394 §2.2.2 with the default initial value.</summary>
    public static byte[] Unwrap(WebCryptoKey key, byte[] ciphertext)
    {
        if (ciphertext.Length % 8 != 0 || ciphertext.Length < 24)
        {
            throw WebCryptoException.OperationError("AES-KW unwraps a multiple of 8 bytes, at least 24.");
        }

        using var aes = Create(((SecretKeyMaterial)key.Material).Bytes);
        var n = (ciphertext.Length / 8) - 1;
        var a = BinaryPrimitives.ReadUInt64BigEndian(ciphertext);
        var r = ciphertext.AsSpan(8).ToArray();
        Span<byte> block = stackalloc byte[16];
        Span<byte> output = stackalloc byte[16];
        for (var j = 5; j >= 0; j--)
        {
            for (var i = n; i >= 1; i--)
            {
                BinaryPrimitives.WriteUInt64BigEndian(block, a ^ (ulong)((n * j) + i));
                r.AsSpan((i - 1) * 8, 8).CopyTo(block[8..]);
                aes.DecryptEcb(block, output, PaddingMode.None);
                a = BinaryPrimitives.ReadUInt64BigEndian(output);
                output[8..].CopyTo(r.AsSpan((i - 1) * 8, 8));
            }
        }

        Span<byte> check = stackalloc byte[8];
        Span<byte> expected = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(check, a);
        BinaryPrimitives.WriteUInt64BigEndian(expected, KeyWrapIv);
        return CryptographicOperations.FixedTimeEquals(check, expected)
            ? r
            : throw WebCryptoException.OperationError("The AES-KW integrity check failed.");
    }

    internal static Aes Create(byte[] secret)
    {
        var aes = Aes.Create();
        aes.Key = secret;
        return aes;
    }

    private static KeyMaterialResult Result(CryptoAlgorithm mode, byte[] bytes) =>
        new(KeyType.Secret, new AesKeyAlgorithm(mode, bytes.Length * 8), new SecretKeyMaterial(bytes));

    private static string JwkAlg(CryptoAlgorithm mode, int bits) => $"A{bits}" + mode switch
    {
        CryptoAlgorithm.AesCtr => "CTR",
        CryptoAlgorithm.AesCbc => "CBC",
        CryptoAlgorithm.AesGcm => "GCM",
        CryptoAlgorithm.AesKw => "KW",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static void RequireIvLength(byte[] value, int length, string member)
    {
        if (value.Length != length)
        {
            throw WebCryptoException.OperationError($"The {member} member must be {length} bytes.");
        }
    }

    private static int TagBytes(int? tagLength) => tagLength switch
    {
        null => 16,
        32 or 64 or 96 or 104 or 112 or 120 or 128 => tagLength.Value / 8,
        _ => throw WebCryptoException.OperationError("The AES-GCM tagLength must be 32, 64, 96, 104, 112, 120 or 128."),
    };

    /// <summary>NIST SP 800-38A §6.5 with the standard incrementing function on
    /// the low <see cref="AesCtrParams.Length"/> bits of the counter block.</summary>
    private static byte[] Ctr(byte[] secret, AesCtrParams parameters, byte[] input)
    {
        RequireIvLength(parameters.Counter, 16, "counter");
        if (parameters.Length is 0 or > 128)
        {
            throw WebCryptoException.OperationError("The AES-CTR length must be between 1 and 128.");
        }

        var blocks = (input.Length + 15) / 16;
        var mask = parameters.Length == 128 ? UInt128.MaxValue : (UInt128.One << parameters.Length) - 1;
        if (parameters.Length < 64 && (ulong)blocks > (ulong)(mask + 1))
        {
            throw WebCryptoException.OperationError("The data is too long for the AES-CTR counter length.");
        }

        var counter = BinaryPrimitives.ReadUInt128BigEndian(parameters.Counter);
        var fixedBits = counter & ~mask;
        var stream = new byte[blocks * 16];
        for (var i = 0; i < blocks; i++)
        {
            BinaryPrimitives.WriteUInt128BigEndian(stream.AsSpan(i * 16, 16), fixedBits | ((counter + (UInt128)(uint)i) & mask));
        }

        using var aes = Create(secret);
        var keyStream = aes.EncryptEcb(stream, PaddingMode.None);
        var output = new byte[input.Length];
        for (var i = 0; i < input.Length; i++)
        {
            output[i] = (byte)(input[i] ^ keyStream[i]);
        }

        return output;
    }
}
