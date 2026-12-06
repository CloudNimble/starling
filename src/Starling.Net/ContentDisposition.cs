// SPDX-License-Identifier: Apache-2.0
using StarlingUrl = global::Starling.Url.Url;

namespace Starling.Net;

/// <summary>RFC 6266 <c>Content-Disposition</c> for a navigation response.</summary>
public static class ContentDisposition
{
    /// <summary>Whether the header value names the <c>attachment</c> disposition type.</summary>
    public static bool IsAttachment(string? value)
    {
        if (value is null)
        {
            return false;
        }

        var semicolon = value.IndexOf(';', StringComparison.Ordinal);
        var type = (semicolon < 0 ? value : value[..semicolon]).Trim();
        return type.Equals("attachment", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The <c>filename*</c> or <c>filename</c> parameter, else the last segment of
    /// <paramref name="url"/>'s path, else <c>download</c>. Path separators never survive.</summary>
    public static string Filename(string? value, StarlingUrl url)
    {
        string? plain = null;
        string? extended = null;
        foreach (var part in (value ?? "").Split(';').Skip(1))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                continue;
            }

            var name = part[..equals].Trim();
            var raw = part[(equals + 1)..].Trim();
            if (name.Equals("filename*", StringComparison.OrdinalIgnoreCase))
            {
                extended = DecodeExtended(raw);
            }
            else if (name.Equals("filename", StringComparison.OrdinalIgnoreCase))
            {
                plain = raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"' ? raw[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal) : raw;
            }
        }

        var segment = url.Path.Split('/').LastOrDefault(static s => s.Length > 0);
        var chosen = extended ?? plain ?? (segment is null ? null : Uri.UnescapeDataString(segment));
        var safe = chosen is null ? "" : Path.GetFileName(chosen.Replace('\\', '/')).Trim();
        return safe.Length == 0 ? "download" : safe;
    }

    // RFC 8187: charset'language'percent-encoded bytes. Only UTF-8 and ISO-8859-1 are required.
    private static string? DecodeExtended(string raw)
    {
        var parts = raw.Split('\'', 3);
        if (parts.Length != 3)
        {
            return null;
        }

        System.Text.Encoding? encoding = parts[0].ToUpperInvariant() switch
        {
            "UTF-8" => System.Text.Encoding.UTF8,
            "ISO-8859-1" => System.Text.Encoding.Latin1,
            _ => null,
        };
        if (encoding is null)
        {
            return null;
        }

        var bytes = new List<byte>(parts[2].Length);
        for (var i = 0; i < parts[2].Length; i++)
        {
            var c = parts[2][i];
            if (c == '%' && i + 2 < parts[2].Length
                && byte.TryParse(parts[2].AsSpan(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            {
                bytes.Add(b);
                i += 2;
            }
            else
            {
                bytes.Add((byte)c);
            }
        }

        return encoding.GetString([.. bytes]);
    }
}
