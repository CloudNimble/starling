// SPDX-License-Identifier: Apache-2.0
namespace Starling.Net;

/// <summary>
/// The MIME Sniffing Standard's computed MIME type of a resource that a
/// navigation loads (§7 "determining the computed MIME type of a resource"),
/// and the MIME type groups the HTML loading algorithm dispatches on.
/// </summary>
public static class MimeSniffing
{
    // §5.2 "reading the resource header": at most 1445 bytes take part.
    private const int ResourceHeaderLength = 1445;

    private static readonly byte[][] HtmlPatterns =
    [
        "<!DOCTYPE HTML"u8.ToArray(), "<HTML"u8.ToArray(), "<HEAD"u8.ToArray(), "<SCRIPT"u8.ToArray(), "<IFRAME"u8.ToArray(),
        "<H1"u8.ToArray(), "<DIV"u8.ToArray(), "<FONT"u8.ToArray(), "<TABLE"u8.ToArray(), "<A"u8.ToArray(), "<STYLE"u8.ToArray(),
        "<TITLE"u8.ToArray(), "<B"u8.ToArray(), "<BODY"u8.ToArray(), "<BR"u8.ToArray(), "<P"u8.ToArray(),
    ];

    /// <summary>§7.1 for a resource in a browsing context.</summary>
    /// <param name="contentType">The raw <c>Content-Type</c> value, or null when the response has none.</param>
    /// <param name="noSniff">True when the response carries <c>X-Content-Type-Options: nosniff</c>.</param>
    /// <param name="body">The response body. Only its first 1445 bytes are read.</param>
    public static MimeTypeRecord ComputedType(string? contentType, bool noSniff, ReadOnlySpan<byte> body)
    {
        var header = body[..Math.Min(body.Length, ResourceHeaderLength)];
        var supplied = contentType is null ? null : MimeTypeRecord.Parse(contentType);
        if (supplied is null || supplied.Essence is "unknown/unknown" or "application/unknown" or "*/*")
        {
            return IdentifyUnknown(header, sniffScriptable: !noSniff);
        }

        if (noSniff)
        {
            return supplied;
        }

        // §7.1 step 3: servers that label every file text/plain send exactly these values.
        if (contentType is "text/plain" or "text/plain; charset=ISO-8859-1" or "text/plain; charset=iso-8859-1" or "text/plain; charset=UTF-8")
        {
            return HasTextBom(header) || !IsBinary(header) ? supplied : Parse("application/octet-stream");
        }

        if (supplied.Type == "image" && IdentifyImage(header) is { } image)
        {
            return image;
        }

        return supplied;
    }

    /// <summary>§4.6 "HTML MIME type".</summary>
    public static bool IsHtml(MimeTypeRecord type) => type.Essence == "text/html";

    /// <summary>§4.6 "XML MIME type": a <c>+xml</c> subtype, <c>text/xml</c> or <c>application/xml</c>.</summary>
    public static bool IsXml(MimeTypeRecord type) =>
        type.Subtype.EndsWith("+xml", StringComparison.Ordinal) || type.Essence is "text/xml" or "application/xml";

    /// <summary>§4.6 "JavaScript MIME type".</summary>
    public static bool IsJavaScript(MimeTypeRecord type) => type.Essence is
        "application/ecmascript" or "application/javascript" or "application/x-ecmascript" or "application/x-javascript"
        or "text/ecmascript" or "text/javascript" or "text/javascript1.0" or "text/javascript1.1" or "text/javascript1.2"
        or "text/javascript1.3" or "text/javascript1.4" or "text/javascript1.5" or "text/jscript" or "text/livescript"
        or "text/x-ecmascript" or "text/x-javascript";

    /// <summary>§4.6 "JSON MIME type": a <c>+json</c> subtype, <c>application/json</c> or <c>text/json</c>.</summary>
    public static bool IsJson(MimeTypeRecord type) =>
        type.Subtype.EndsWith("+json", StringComparison.Ordinal) || type.Essence is "application/json" or "text/json";

    // §7.1 "rules for identifying an unknown MIME type".
    private static MimeTypeRecord IdentifyUnknown(ReadOnlySpan<byte> header, bool sniffScriptable)
    {
        if (sniffScriptable)
        {
            var start = SkipWhitespace(header);
            foreach (var pattern in HtmlPatterns)
            {
                if (MatchesTag(header[start..], pattern))
                {
                    return Parse("text/html");
                }
            }

            // The comment pattern takes no tag-terminating byte.
            if (header[start..].StartsWith("<!--"u8))
            {
                return Parse("text/html");
            }

            if (header[start..].StartsWith("<?xml"u8))
            {
                return Parse("text/xml");
            }

            if (header.StartsWith("%PDF-"u8))
            {
                return Parse("application/pdf");
            }
        }

        if (header.StartsWith("%!PS-Adobe-"u8))
        {
            return Parse("application/postscript");
        }

        if (HasTextBom(header))
        {
            return Parse("text/plain");
        }

        if (IdentifyImage(header) is { } image)
        {
            return image;
        }

        if (header is [0x1F, 0x8B, 0x08, ..])
        {
            return Parse("application/x-gzip");
        }

        if (header.StartsWith("PK\u0003\u0004"u8))
        {
            return Parse("application/zip");
        }

        if (header.StartsWith("Rar!\u001A\u0007\u0000"u8))
        {
            return Parse("application/x-rar-compressed");
        }

        return IsBinary(header) ? Parse("application/octet-stream") : Parse("text/plain");
    }

    // §6.1 "matching an image type pattern".
    private static MimeTypeRecord? IdentifyImage(ReadOnlySpan<byte> header)
    {
        string? essence = header switch
        {
            [0x00, 0x00, 0x01, 0x00, ..] => "image/x-icon",
            [0x00, 0x00, 0x02, 0x00, ..] => "image/x-icon",
            [(byte)'B', (byte)'M', ..] => "image/bmp",
            [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
            [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
            _ when header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8) => "image/gif",
            _ when header.Length >= 14 && header.StartsWith("RIFF"u8) && header[8..14].SequenceEqual("WEBPVP"u8) => "image/webp",
            _ => null,
        };
        return essence is null ? null : Parse(essence);
    }

    // §7.2 "distinguishing if a resource is text or binary", steps 2 and 3.
    private static bool HasTextBom(ReadOnlySpan<byte> header) =>
        header is [0xFE, 0xFF, ..] or [0xFF, 0xFE, ..] or [0xEF, 0xBB, 0xBF, ..];

    // §7.2 "binary data byte".
    private static bool IsBinary(ReadOnlySpan<byte> header)
    {
        foreach (var b in header)
        {
            if (b is <= 0x08 or 0x0B or (>= 0x0E and <= 0x1A) or (>= 0x1C and <= 0x1F))
            {
                return true;
            }
        }

        return false;
    }

    private static int SkipWhitespace(ReadOnlySpan<byte> header)
    {
        var i = 0;
        while (i < header.Length && header[i] is 0x09 or 0x0A or 0x0C or 0x0D or 0x20)
        {
            i++;
        }

        return i;
    }

    // The HTML patterns match ASCII case-insensitively and end at a tag-terminating byte.
    private static bool MatchesTag(ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
    {
        if (data.Length <= pattern.Length)
        {
            return false;
        }

        for (var i = 0; i < pattern.Length; i++)
        {
            var b = data[i];
            if (b is >= (byte)'a' and <= (byte)'z')
            {
                b -= 0x20;
            }

            if (b != pattern[i])
            {
                return false;
            }
        }

        return data[pattern.Length] is 0x20 or 0x3E;
    }

    private static MimeTypeRecord Parse(string essence) =>
        MimeTypeRecord.Parse(essence) ?? throw new InvalidOperationException($"'{essence}' is not a MIME type.");
}
