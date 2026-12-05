// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>AES-GCM (NIST SP 800-38D). <see cref="AesGcm"/> handles 96-bit IVs
/// with the tag sizes the platform allows. Web Crypto also permits other IV
/// lengths and 32- or 64-bit tags, which this class computes from AES-ECB and
/// a constant-time GHASH.</summary>
internal static class GcmCipher
{
    private const long MaxPlaintextBytes = (1L << 36) - 32;

    public static byte[] Encrypt(byte[] key, byte[] iv, byte[] additionalData, int tagBytes, byte[] plaintext)
    {
        RequireIv(iv);
        if (plaintext.LongLength > MaxPlaintextBytes)
        {
            throw WebCryptoException.OperationError("The AES-GCM plaintext is too long.");
        }

        var output = new byte[plaintext.Length + tagBytes];
        if (UseNative(iv, tagBytes))
        {
            using var gcm = new AesGcm(key, tagBytes);
            gcm.Encrypt(iv, plaintext, output.AsSpan(0, plaintext.Length), output.AsSpan(plaintext.Length), additionalData);
            return output;
        }

        using var aes = AesKeys.Create(key);
        var (hashKey, j0) = Setup(aes, iv);
        Gctr(aes, Increment(j0), plaintext, output.AsSpan(0, plaintext.Length));
        Tag(aes, hashKey, j0, additionalData, output.AsSpan(0, plaintext.Length)).AsSpan(0, tagBytes).CopyTo(output.AsSpan(plaintext.Length));
        return output;
    }

    public static byte[] Decrypt(byte[] key, byte[] iv, byte[] additionalData, int tagBytes, byte[] ciphertext)
    {
        RequireIv(iv);
        if (ciphertext.Length < tagBytes)
        {
            throw WebCryptoException.OperationError("The AES-GCM ciphertext is shorter than the tag.");
        }

        var body = ciphertext.AsSpan(0, ciphertext.Length - tagBytes);
        var tag = ciphertext.AsSpan(body.Length);
        var plaintext = new byte[body.Length];
        if (UseNative(iv, tagBytes))
        {
            try
            {
                using var gcm = new AesGcm(key, tagBytes);
                gcm.Decrypt(iv, body, tag, plaintext, additionalData);
                return plaintext;
            }
            catch (AuthenticationTagMismatchException)
            {
                throw WebCryptoException.OperationError("The AES-GCM tag does not match.");
            }
        }

        using var aes = AesKeys.Create(key);
        var (hashKey, j0) = Setup(aes, iv);
        var expected = Tag(aes, hashKey, j0, additionalData, body);
        if (!CryptographicOperations.FixedTimeEquals(expected.AsSpan(0, tagBytes), tag))
        {
            throw WebCryptoException.OperationError("The AES-GCM tag does not match.");
        }

        Gctr(aes, Increment(j0), body, plaintext);
        return plaintext;
    }

    private static bool UseNative(byte[] iv, int tagBytes) =>
        AesGcm.IsSupported && iv.Length == 12 && KeySizes(AesGcm.TagByteSizes, tagBytes);

    private static bool KeySizes(KeySizes sizes, int value) =>
        value >= sizes.MinSize && value <= sizes.MaxSize
        && (sizes.SkipSize == 0 ? value == sizes.MinSize : (value - sizes.MinSize) % sizes.SkipSize == 0);

    // NIST SP 800-38D §5.2.1.1 requires an IV of at least one bit.
    private static void RequireIv(byte[] iv)
    {
        if (iv.Length == 0)
        {
            throw WebCryptoException.OperationError("The AES-GCM iv must not be empty.");
        }
    }

    private static (UInt128 HashKey, UInt128 J0) Setup(Aes aes, byte[] iv)
    {
        Span<byte> block = stackalloc byte[16];
        aes.EncryptEcb(new byte[16], block, PaddingMode.None);
        var hashKey = BinaryPrimitives.ReadUInt128BigEndian(block);
        if (iv.Length == 12)
        {
            block.Clear();
            iv.CopyTo(block);
            block[15] = 1;
            return (hashKey, BinaryPrimitives.ReadUInt128BigEndian(block));
        }

        var y = Ghash(hashKey, UInt128.Zero, iv);
        y = Multiply(y ^ (UInt128)((ulong)iv.LongLength * 8), hashKey);
        return (hashKey, y);
    }

    private static byte[] Tag(Aes aes, UInt128 hashKey, UInt128 j0, ReadOnlySpan<byte> additionalData, ReadOnlySpan<byte> ciphertext)
    {
        var s = Ghash(hashKey, UInt128.Zero, additionalData);
        s = Ghash(hashKey, s, ciphertext);
        var lengths = ((UInt128)((ulong)additionalData.Length * 8) << 64) | (ulong)ciphertext.Length * 8;
        s = Multiply(s ^ lengths, hashKey);
        Span<byte> sBytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(sBytes, s);
        var tag = new byte[16];
        Gctr(aes, j0, sBytes, tag);
        return tag;
    }

    /// <summary>Absorbs <paramref name="data"/>, zero-padded to whole blocks.</summary>
    private static UInt128 Ghash(UInt128 hashKey, UInt128 y, ReadOnlySpan<byte> data)
    {
        Span<byte> block = stackalloc byte[16];
        for (var offset = 0; offset < data.Length; offset += 16)
        {
            var chunk = data.Slice(offset, Math.Min(16, data.Length - offset));
            block.Clear();
            chunk.CopyTo(block);
            y = Multiply(y ^ BinaryPrimitives.ReadUInt128BigEndian(block), hashKey);
        }

        return y;
    }

    /// <summary>Multiplication in GF(2^128) (SP 800-38D §6.3), without
    /// data-dependent branches.</summary>
    private static UInt128 Multiply(UInt128 x, UInt128 y)
    {
        var z = UInt128.Zero;
        var v = y;
        var reduction = (UInt128)0xE100000000000000UL << 64;
        for (var i = 127; i >= 0; i--)
        {
            var bit = (x >> i) & UInt128.One;
            z ^= v & (UInt128.Zero - bit);
            var lsb = v & UInt128.One;
            v = (v >> 1) ^ (reduction & (UInt128.Zero - lsb));
        }

        return z;
    }

    private static UInt128 Increment(UInt128 block) =>
        (block & ~(UInt128)uint.MaxValue) | (uint)((uint)block + 1);

    private static void Gctr(Aes aes, UInt128 counter, ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (input.IsEmpty)
        {
            return;
        }

        var blocks = (input.Length + 15) / 16;
        var counters = new byte[blocks * 16];
        for (var i = 0; i < blocks; i++)
        {
            BinaryPrimitives.WriteUInt128BigEndian(counters.AsSpan(i * 16, 16), counter);
            counter = Increment(counter);
        }

        var keyStream = aes.EncryptEcb(counters, PaddingMode.None);
        for (var i = 0; i < input.Length; i++)
        {
            output[i] = (byte)(input[i] ^ keyStream[i]);
        }
    }
}
