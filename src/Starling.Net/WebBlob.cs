// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Net;

public class WebBlob(ReadOnlyMemory<byte> bytes, string type)
{
    public ReadOnlyMemory<byte> Bytes { get; } = bytes;
    public int Size => Bytes.Length;
    public string Type { get; } = type;

    public string Text() => Encoding.UTF8.GetString(Bytes.Span);

    public ReadOnlyMemory<byte> ArrayBuffer() => Bytes;

    public WebBlob Slice(int start, int end, string type)
    {
        int first = Offset(start);
        return new WebBlob(Bytes.Slice(first, Math.Max(Offset(end) - first, 0)), NormalizeType(type));
    }

    private int Offset(int index) => index < 0 ? Math.Max(Size + index, 0) : Math.Min(index, Size);

    public static string NormalizeType(string type)
    {
        foreach (char ch in type)
        {
            if (ch < 0x20 || ch > 0x7E)
            {
                return "";
            }
        }

        return type.ToLowerInvariant();
    }
}

public sealed class WebFile(ReadOnlyMemory<byte> bytes, string type, string name, long lastModified) : WebBlob(bytes, type)
{
    public string Name { get; } = name;
    public long LastModified { get; } = lastModified;
}
