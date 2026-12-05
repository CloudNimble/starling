// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace Starling.Net.Crypto;

/// <summary>The <c>RsaOtherPrimesInfo</c> dictionary. A null member is absent.</summary>
public sealed record RsaOtherPrimesInfo
{
    public string? R { get; init; }

    public string? D { get; init; }

    public string? T { get; init; }
}

/// <summary>The <c>JsonWebKey</c> dictionary (§15). A null member is absent.</summary>
public sealed record JsonWebKey
{
    public string? Kty { get; init; }

    public string? Use { get; init; }

    public IReadOnlyList<string>? KeyOps { get; init; }

    public string? Alg { get; init; }

    public bool? Ext { get; init; }

    public string? Crv { get; init; }

    public string? X { get; init; }

    public string? Y { get; init; }

    public string? D { get; init; }

    public string? N { get; init; }

    public string? E { get; init; }

    public string? P { get; init; }

    public string? Q { get; init; }

    public string? Dp { get; init; }

    public string? Dq { get; init; }

    public string? Qi { get; init; }

    public IReadOnlyList<RsaOtherPrimesInfo>? Oth { get; init; }

    public string? K { get; init; }

    /// <summary>UTF-8 JSON with the members in the order that converting the
    /// dictionary to a script object gives them (Web IDL §3.2.17), as
    /// <c>JSON.stringify</c> of that object would write them.</summary>
    public byte[] ToUtf8Json()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            WriteString(writer, "alg", Alg);
            WriteString(writer, "crv", Crv);
            WriteString(writer, "d", D);
            WriteString(writer, "dp", Dp);
            WriteString(writer, "dq", Dq);
            WriteString(writer, "e", E);
            if (Ext is { } ext)
            {
                writer.WriteBoolean("ext", ext);
            }

            WriteString(writer, "k", K);
            if (KeyOps is { } keyOps)
            {
                writer.WriteStartArray("key_ops");
                foreach (var op in keyOps)
                {
                    writer.WriteStringValue(op);
                }

                writer.WriteEndArray();
            }

            WriteString(writer, "kty", Kty);
            WriteString(writer, "n", N);
            if (Oth is { } oth)
            {
                writer.WriteStartArray("oth");
                foreach (var prime in oth)
                {
                    writer.WriteStartObject();
                    WriteString(writer, "d", prime.D);
                    WriteString(writer, "r", prime.R);
                    WriteString(writer, "t", prime.T);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            WriteString(writer, "p", P);
            WriteString(writer, "q", Q);
            WriteString(writer, "qi", Qi);
            WriteString(writer, "use", Use);
            WriteString(writer, "x", X);
            WriteString(writer, "y", Y);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>§13 "parse a JWK": JSON text converted to the dictionary. Members
    /// follow Web IDL conversion: a string member takes the ECMAScript ToString of
    /// a primitive, and <c>ext</c> takes ToBoolean.</summary>
    /// <exception cref="WebCryptoException">The text is not JSON, a member does
    /// not convert, or <c>kty</c> is absent.</exception>
    public static JsonWebKey ParseUtf8Json(ReadOnlySpan<byte> utf8)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(Encoding.UTF8.GetString(utf8));
        }
        catch (JsonException ex)
        {
            throw WebCryptoException.DataError("The unwrapped key is not JSON: " + ex.Message);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind is JsonValueKind.Null)
            {
                throw WebCryptoException.DataError("The JWK has no kty member.");
            }

            if (root.ValueKind is not JsonValueKind.Object)
            {
                throw new WebCryptoException(WebCryptoErrorKind.Type, "The JWK is not an object.");
            }

            var key = new JsonWebKey
            {
                Alg = Text(root, "alg"),
                Crv = Text(root, "crv"),
                D = Text(root, "d"),
                Dp = Text(root, "dp"),
                Dq = Text(root, "dq"),
                E = Text(root, "e"),
                Ext = root.TryGetProperty("ext", out var ext) ? Truthy(ext) : null,
                K = Text(root, "k"),
                KeyOps = root.TryGetProperty("key_ops", out var keyOps) ? TextList(keyOps) : null,
                Kty = Text(root, "kty"),
                N = Text(root, "n"),
                Oth = root.TryGetProperty("oth", out var oth) ? PrimeList(oth) : null,
                P = Text(root, "p"),
                Q = Text(root, "q"),
                Qi = Text(root, "qi"),
                Use = Text(root, "use"),
                X = Text(root, "x"),
                Y = Text(root, "y"),
            };
            return key.Kty is null ? throw WebCryptoException.DataError("The JWK has no kty member.") : key;
        }
    }

    internal static byte[] DecodeBase64Url(string? value, string member)
    {
        if (value is null)
        {
            throw WebCryptoException.DataError($"The JWK has no {member} member.");
        }

        try
        {
            return Base64Url.DecodeFromChars(value);
        }
        catch (FormatException)
        {
            throw WebCryptoException.DataError($"The JWK {member} member is not base64url.");
        }
    }

    internal static string EncodeBase64Url(ReadOnlySpan<byte> bytes) => Base64Url.EncodeToString(bytes);

    private static void WriteString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    private static string? Text(JsonElement owner, string name)
    {
        if (!owner.TryGetProperty(name, out var value))
        {
            return null;
        }

        return ItemText(value);
    }

    private static string ItemText(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.String => item.GetString()!,
        JsonValueKind.Number => NumberText(item.GetDouble()),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        JsonValueKind.Array => string.Join(',', item.EnumerateArray().Select(inner => inner.ValueKind is JsonValueKind.Null ? "" : ItemText(inner))),
        _ => "[object Object]",
    };

    private static string NumberText(double number) =>
        number == Math.Floor(number) && Math.Abs(number) < 1e21 ? number.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
            : number.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static bool Truthy(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.False or JsonValueKind.Null => false,
        JsonValueKind.String => value.GetString()!.Length > 0,
        JsonValueKind.Number => value.GetDouble() != 0,
        _ => true,
    };

    private static List<string>? TextList(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => throw new WebCryptoException(WebCryptoErrorKind.Type, "The JWK key_ops member is not a sequence."),
        JsonValueKind.Array => [.. value.EnumerateArray().Select(ItemText)],
        _ => throw new WebCryptoException(WebCryptoErrorKind.Type, "The JWK key_ops member is not a sequence."),
    };

    private static List<RsaOtherPrimesInfo> PrimeList(JsonElement value)
    {
        if (value.ValueKind is not JsonValueKind.Array)
        {
            throw new WebCryptoException(WebCryptoErrorKind.Type, "The JWK oth member is not a sequence.");
        }

        var primes = new List<RsaOtherPrimesInfo>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind is JsonValueKind.Null)
            {
                primes.Add(new RsaOtherPrimesInfo());
                continue;
            }

            if (item.ValueKind is not JsonValueKind.Object)
            {
                throw new WebCryptoException(WebCryptoErrorKind.Type, "An oth entry is not an object.");
            }

            primes.Add(new RsaOtherPrimesInfo { D = Text(item, "d"), R = Text(item, "r"), T = Text(item, "t") });
        }

        return primes;
    }
}
