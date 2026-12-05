// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;

namespace Starling.Net.Crypto;

/// <summary>HMAC (§31).</summary>
internal static class HmacKeys
{
    private const KeyUsages Allowed = KeyUsages.Sign | KeyUsages.Verify;

    public static KeyMaterialResult Generate(HmacKeyGenParams parameters, KeyUsages usages)
    {
        KeyChecks.RequireUsages(usages, Allowed, "HMAC");
        var length = parameters.Length switch
        {
            null => CryptoAlgorithms.BlockBits(parameters.Hash),
            0 => throw WebCryptoException.OperationError("The HMAC key length must not be zero."),
            > int.MaxValue - 7 => throw WebCryptoException.OperationError("The HMAC key length is too large."),
            var bits => (int)bits.Value,
        };
        var bytes = RandomNumberGenerator.GetBytes((length + 7) / 8);
        if (length % 8 != 0)
        {
            bytes[^1] &= (byte)(0xFF << (8 - (length % 8)));
        }

        return new KeyMaterialResult(KeyType.Secret, new HmacKeyAlgorithm(parameters.Hash, length), new SecretKeyMaterial(bytes));
    }

    public static KeyMaterialResult Import(HmacImportParams parameters, KeyFormat format, KeyData data, bool extractable, KeyUsages usages)
    {
        if (parameters.Length == 0)
        {
            throw WebCryptoException.DataError("The HMAC key length must not be zero.");
        }

        KeyChecks.RequireUsages(usages, Allowed, "HMAC");
        byte[] bytes;
        switch (format, data)
        {
            case (KeyFormat.Raw, KeyData.Bytes raw):
                bytes = raw.Data;
                break;
            case (KeyFormat.Jwk, KeyData.Jwk { Key: var jwk }):
                KeyChecks.RequireKty(jwk, "oct");
                bytes = JsonWebKey.DecodeBase64Url(jwk.K, "k");
                if (jwk.Alg is { } alg && alg != JwkAlg(parameters.Hash))
                {
                    throw WebCryptoException.DataError($"The JWK alg member must be \"{JwkAlg(parameters.Hash)}\".");
                }

                KeyChecks.CheckJwkUse(jwk, usages, extractable, "sig");
                break;
            case (KeyFormat.Jwk, _):
                throw WebCryptoException.DataError("The key data is not a JWK.");
            default:
                throw WebCryptoException.NotSupportedError($"HMAC keys cannot be imported as {format}.");
        }

        var length = (long)bytes.Length * 8;
        if (length == 0)
        {
            throw WebCryptoException.DataError("The HMAC key must not be empty.");
        }

        if (parameters.Length is { } requested)
        {
            if (requested > length || requested <= length - 8)
            {
                throw WebCryptoException.DataError("The HMAC length member does not match the key data.");
            }

            length = requested;
        }

        return new KeyMaterialResult(KeyType.Secret, new HmacKeyAlgorithm(parameters.Hash, (int)length), new SecretKeyMaterial(bytes));
    }

    public static ExportedKey Export(WebCryptoKey key, KeyFormat format)
    {
        var bytes = ((SecretKeyMaterial)key.Material).Bytes;
        var algorithm = (HmacKeyAlgorithm)key.Algorithm;
        return format switch
        {
            KeyFormat.Raw => new ExportedKey.Bytes(bytes.ToArray()),
            KeyFormat.Jwk => new ExportedKey.Jwk(new JsonWebKey
            {
                Kty = "oct",
                K = JsonWebKey.EncodeBase64Url(bytes),
                Alg = JwkAlg(algorithm.Hash),
                KeyOps = CryptoAlgorithms.UsageList(key.Usages),
                Ext = key.Extractable,
            }),
            _ => throw WebCryptoException.NotSupportedError($"HMAC keys cannot be exported as {format}."),
        };
    }

    public static uint KeyLength(HmacKeyLengthParams parameters) => parameters.Length switch
    {
        null => (uint)CryptoAlgorithms.BlockBits(parameters.Hash),
        0 => throw new WebCryptoException(WebCryptoErrorKind.Type, "The HMAC key length must not be zero."),
        var bits => bits.Value,
    };

    public static byte[] Sign(WebCryptoKey key, byte[] message)
    {
        var algorithm = (HmacKeyAlgorithm)key.Algorithm;
        return CryptographicOperations.HmacData(CryptoAlgorithms.HashName(algorithm.Hash), ((SecretKeyMaterial)key.Material).Bytes, message);
    }

    public static bool Verify(WebCryptoKey key, byte[] signature, byte[] message) =>
        CryptographicOperations.FixedTimeEquals(Sign(key, message), signature);

    private static string JwkAlg(DigestAlgorithm hash) => hash switch
    {
        DigestAlgorithm.Sha1 => "HS1",
        DigestAlgorithm.Sha256 => "HS256",
        DigestAlgorithm.Sha384 => "HS384",
        DigestAlgorithm.Sha512 => "HS512",
        _ => throw new ArgumentOutOfRangeException(nameof(hash)),
    };
}
