// SPDX-License-Identifier: Apache-2.0
using System.Security.Cryptography;

namespace Starling.Js.Hosting;

public sealed class WindowCrypto
{
    public const int MaximumRandomBytes = 65_536;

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
