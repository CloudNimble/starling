// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;

namespace Starling.Net.Fetch;

/// <summary>Subresource Integrity §3.3: checks a body against integrity metadata.</summary>
public static class Integrity
{
    /// <summary>"Do bytes match metadataList": true when the metadata has no
    /// valid entry, or when a digest of the strongest algorithm in it matches.</summary>
    public static bool Matches(ReadOnlySpan<byte> bytes, string metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var strongest = 0;
        var expected = new List<(int Strength, string Digest)>();
        foreach (var token in metadata.Split([' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = token.IndexOf('-', StringComparison.Ordinal);
            if (dash < 0)
            {
                continue;
            }

            var strength = Strength(token.AsSpan(0, dash));
            if (strength == 0)
            {
                continue;
            }

            var value = token[(dash + 1)..];
            var options = value.IndexOf('?', StringComparison.Ordinal);
            expected.Add((strength, Normalize(options < 0 ? value : value[..options])));
            strongest = Math.Max(strongest, strength);
        }

        if (strongest == 0)
        {
            return true;
        }

        var actual = Normalize(Convert.ToBase64String(strongest switch
        {
            256 => SHA256.HashData(bytes),
            384 => SHA384.HashData(bytes),
            _ => SHA512.HashData(bytes),
        }));
        foreach (var (strength, digest) in expected)
        {
            if (strength == strongest && digest == actual)
            {
                return true;
            }
        }

        return false;
    }

    private static int Strength(ReadOnlySpan<char> algorithm) =>
        algorithm.Equals("sha256", StringComparison.OrdinalIgnoreCase) ? 256
        : algorithm.Equals("sha384", StringComparison.OrdinalIgnoreCase) ? 384
        : algorithm.Equals("sha512", StringComparison.OrdinalIgnoreCase) ? 512
        : 0;

    // base64 and base64url spell the same digest.
    private static string Normalize(string digest) => digest.TrimEnd('=').Replace('-', '+').Replace('_', '/');
}
