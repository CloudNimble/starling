// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>HKDF and PBKDF2 (§33, §34).</summary>
internal static class KdfKeys
{
    private const KeyUsages Allowed = KeyUsages.DeriveKey | KeyUsages.DeriveBits;

    public static KeyMaterialResult Import(CryptoAlgorithm algorithm, KeyFormat format, KeyData data, bool extractable, KeyUsages usages)
    {
        var name = CryptoAlgorithms.Name(algorithm);
        if (format != KeyFormat.Raw || data is not KeyData.Bytes raw)
        {
            throw WebCryptoException.NotSupportedError($"{name} keys can only be imported as raw.");
        }

        KeyChecks.RequireUsages(usages, Allowed, name);
        if (extractable)
        {
            throw WebCryptoException.SyntaxError($"{name} keys cannot be extractable.");
        }

        return new KeyMaterialResult(KeyType.Secret, new KdfKeyAlgorithm(algorithm), new SecretKeyMaterial(raw.Data));
    }

    public static byte[] DeriveBits(DeriveParams parameters, WebCryptoKey key, uint? length)
    {
        if (length is not { } bits || bits % 8 != 0)
        {
            throw WebCryptoException.OperationError("The length must be a multiple of 8.");
        }

        var secret = ((SecretKeyMaterial)key.Material).Bytes;
        var bytes = (int)(bits / 8);
        switch (parameters)
        {
            case HkdfParams hkdf:
                if (bytes > 255 * CryptoAlgorithms.OutputBytes(hkdf.Hash))
                {
                    throw WebCryptoException.OperationError("The length exceeds 255 hash outputs.");
                }

                return bytes == 0 ? [] : HKDF.DeriveKey(CryptoAlgorithms.HashName(hkdf.Hash), secret, bytes, hkdf.Salt, hkdf.Info);
            case Pbkdf2Params pbkdf2:
                if (pbkdf2.Iterations == 0)
                {
                    throw WebCryptoException.OperationError("The iterations member must not be zero.");
                }

                if (bytes == 0)
                {
                    return [];
                }

                if (pbkdf2.Iterations > int.MaxValue)
                {
                    throw WebCryptoException.OperationError("The iterations member is too large.");
                }

                return Rfc2898DeriveBytes.Pbkdf2(secret, pbkdf2.Salt, (int)pbkdf2.Iterations, CryptoAlgorithms.HashName(pbkdf2.Hash), bytes);
            default:
                throw new ArgumentOutOfRangeException(nameof(parameters));
        }
    }
}
