// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net.Crypto;

internal static class KeyChecks
{
    /// <summary>Throws a SyntaxError when <paramref name="usages"/> holds a usage
    /// outside <paramref name="allowed"/>.</summary>
    public static void RequireUsages(KeyUsages usages, KeyUsages allowed, string algorithm)
    {
        if ((usages & ~allowed) != 0)
        {
            throw WebCryptoException.SyntaxError($"{algorithm} keys cannot have the usages {string.Join(", ", CryptoAlgorithms.UsageList(usages & ~allowed))}.");
        }
    }

    public static void RequireKty(JsonWebKey jwk, string kty)
    {
        if (jwk.Kty != kty)
        {
            throw WebCryptoException.DataError($"The JWK kty member must be \"{kty}\".");
        }
    }

    /// <summary>The <c>use</c>, <c>key_ops</c> and <c>ext</c> checks that every
    /// JWK import shares, in the order the algorithms list them.</summary>
    public static void CheckJwkUse(JsonWebKey jwk, KeyUsages usages, bool extractable, string use)
    {
        if (usages != KeyUsages.None && jwk.Use is { } actual && actual != use)
        {
            throw WebCryptoException.DataError($"The JWK use member must be \"{use}\".");
        }

        if (jwk.KeyOps is { } keyOps)
        {
            if (keyOps.Count != keyOps.Distinct(StringComparer.Ordinal).Count())
            {
                throw WebCryptoException.DataError("The JWK key_ops member has duplicate values.");
            }

            foreach (var usage in CryptoAlgorithms.UsageList(usages))
            {
                if (!keyOps.Contains(usage, StringComparer.Ordinal))
                {
                    throw WebCryptoException.DataError($"The JWK key_ops member does not allow \"{usage}\".");
                }
            }
        }

        if (jwk.Ext == false && extractable)
        {
            throw WebCryptoException.DataError("The JWK is not extractable.");
        }
    }
}
