// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;
using Starling.Net.Crypto;

namespace Starling.Js.Hosting;

/// <summary>The <c>Crypto</c> object of a global (Web Crypto §10).</summary>
public sealed class WindowCrypto
{
    public const int MaximumRandomBytes = 65_536;

    public SubtleCrypto Subtle { get; } = new();

    public string RandomUUID() => Guid.NewGuid().ToString("D");

    public static bool TryFillRandomValues(Span<byte> bytes)
    {
        if (bytes.Length > MaximumRandomBytes)
        {
            return false;
        }

        RandomNumberGenerator.Fill(bytes);
        return true;
    }
}
