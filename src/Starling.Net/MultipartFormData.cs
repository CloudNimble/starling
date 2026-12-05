// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Common;
using Starling.Net.Fetch;

namespace Starling.Net;

/// <summary>
/// Parses a <c>multipart/form-data</c> body (RFC 7578) into form entries, as
/// the Fetch Standard's <c>formData()</c> requires. A part with a
/// <c>filename</c> parameter becomes a file; any other part becomes UTF-8 text.
/// </summary>
public static class MultipartFormData
{
    // RFC 2046 section 5.1.1.
    private const int MaxBoundaryLength = 70;
    private const string BoundarySymbols = "'()+_,-./:=? ";

    private static ReadOnlySpan<byte> Crlf => "\r\n"u8;

    /// <summary>Parses a body. The error names what is malformed.</summary>
    /// <param name="body">The whole body.</param>
    /// <param name="contentType">The body's <c>Content-Type</c>, which carries the boundary.</param>
    /// <param name="lastModified">The <c>lastModified</c> of each file, in milliseconds since the Unix epoch.</param>
    public static Result<WebFormData, string> Parse(ReadOnlySpan<byte> body, string contentType, long lastModified)
    {
        if (FetchHeaderRules.MimeEssence(contentType) != "multipart/form-data")
        {
            return Result<WebFormData, string>.Err("The body is not multipart/form-data.");
        }

        var boundary = BoundaryOf(contentType);
        if (boundary is null)
        {
            return Result<WebFormData, string>.Err("The multipart/form-data Content-Type has no valid boundary.");
        }

        var dashBoundary = Encoding.ASCII.GetBytes("--" + boundary);
        var delimiter = Encoding.ASCII.GetBytes("\r\n--" + boundary);

        // The first boundary starts the body or follows a preamble line.
        int position;
        if (body.StartsWith(dashBoundary))
        {
            position = dashBoundary.Length;
        }
        else
        {
            var first = body.IndexOf(delimiter);
            if (first < 0)
            {
                return Result<WebFormData, string>.Err("The body has no multipart boundary.");
            }

            position = first + delimiter.Length;
        }

        var form = new WebFormData();
        while (true)
        {
            var rest = body[position..];
            if (rest.StartsWith("--"u8))
            {
                return Result<WebFormData, string>.Ok(form);
            }

            // RFC 2046 lets transport padding follow a boundary.
            var padding = 0;
            while (padding < rest.Length && rest[padding] is (byte)' ' or (byte)'\t')
            {
                padding++;
            }

            if (!rest[padding..].StartsWith(Crlf))
            {
                return Result<WebFormData, string>.Err("A multipart boundary is not followed by a line break.");
            }

            position += padding + Crlf.Length;
            var headers = ReadHeaders(body, ref position);
            if (headers.IsErr)
            {
                return Result<WebFormData, string>.Err(headers.Error);
            }

            var end = body[position..].IndexOf(delimiter);
            if (end < 0)
            {
                return Result<WebFormData, string>.Err("A multipart part has no closing boundary.");
            }

            var content = body.Slice(position, end);
            position += end + delimiter.Length;
            var entry = EntryOf(headers.Value, content, lastModified);
            if (entry.IsErr)
            {
                return Result<WebFormData, string>.Err(entry.Error);
            }

            form.Append(entry.Value);
        }
    }

    private sealed record PartHeaders(string? ContentDisposition, string? ContentType);

    private static Result<PartHeaders, string> ReadHeaders(ReadOnlySpan<byte> body, ref int position)
    {
        string? disposition = null;
        string? type = null;
        while (true)
        {
            var lineLength = body[position..].IndexOf(Crlf);
            if (lineLength < 0)
            {
                return Result<PartHeaders, string>.Err("A multipart part's headers do not end.");
            }

            var line = body.Slice(position, lineLength);
            position += lineLength + Crlf.Length;
            if (line.IsEmpty)
            {
                return Result<PartHeaders, string>.Ok(new PartHeaders(disposition, type));
            }

            var colon = line.IndexOf((byte)':');
            if (colon <= 0)
            {
                return Result<PartHeaders, string>.Err("A multipart part has a malformed header.");
            }

            var name = Encoding.ASCII.GetString(line[..colon]).Trim(' ', '\t');
            var value = Encoding.UTF8.GetString(line[(colon + 1)..]).Trim(' ', '\t');
            if (name.Equals("Content-Disposition", StringComparison.OrdinalIgnoreCase))
            {
                disposition ??= value;
            }
            else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                type ??= value;
            }
        }
    }

    private static Result<WebFormData.Entry, string> EntryOf(PartHeaders headers, ReadOnlySpan<byte> content, long lastModified)
    {
        if (headers.ContentDisposition is not { } disposition)
        {
            return Result<WebFormData.Entry, string>.Err("A multipart part has no Content-Disposition header.");
        }

        var semicolon = disposition.IndexOf(';', StringComparison.Ordinal);
        var dispositionType = (semicolon < 0 ? disposition : disposition[..semicolon]).Trim(' ', '\t');
        if (!dispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
        {
            return Result<WebFormData.Entry, string>.Err("A multipart part's Content-Disposition is not form-data.");
        }

        var parameters = semicolon < 0 ? [] : Parameters(disposition.AsSpan(semicolon + 1), backslashEscapes: false);
        if (parameters is null)
        {
            return Result<WebFormData.Entry, string>.Err("A multipart part has a malformed Content-Disposition.");
        }

        if (!parameters.TryGetValue("name", out var name))
        {
            return Result<WebFormData.Entry, string>.Err("A multipart part has no name.");
        }

        name = UnescapeName(name);
        if (parameters.TryGetValue("filename", out var fileName))
        {
            fileName = UnescapeName(fileName);
            var file = new WebFile(content.ToArray(), headers.ContentType ?? "text/plain", fileName, lastModified);
            return Result<WebFormData.Entry, string>.Ok(new WebFormData.Entry.Binary(name, file, fileName));
        }

        return Result<WebFormData.Entry, string>.Ok(new WebFormData.Entry.Text(name, Encoding.UTF8.GetString(content)));
    }

    // Reverses the HTML multipart/form-data encoding of names and filenames.
    private static string UnescapeName(string value) => value
        .Replace("%0A", "\n", StringComparison.OrdinalIgnoreCase)
        .Replace("%0D", "\r", StringComparison.OrdinalIgnoreCase)
        .Replace("%22", "\"", StringComparison.Ordinal);

    private static string? BoundaryOf(string contentType)
    {
        var semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        if (semicolon < 0 || Parameters(contentType.AsSpan(semicolon + 1), backslashEscapes: true) is not { } parameters
            || !parameters.TryGetValue("boundary", out var boundary))
        {
            return null;
        }

        return boundary.Length is > 0 and <= MaxBoundaryLength && boundary[^1] != ' '
            && boundary.All(c => char.IsAsciiLetterOrDigit(c) || BoundarySymbols.Contains(c, StringComparison.Ordinal))
            ? boundary
            : null;
    }

    /// <summary>The <c>; name=value</c> parameters of a header, lower-cased by
    /// name, first occurrence winning. A value is a token or a quoted string.
    /// Null when malformed.</summary>
    /// <param name="text">The header value after its first semicolon.</param>
    /// <param name="backslashEscapes">Whether a backslash in a quoted string
    /// escapes the next character, as in a MIME type. HTML sends
    /// Content-Disposition names with backslashes as they are.</param>
    private static Dictionary<string, string>? Parameters(ReadOnlySpan<char> text, bool backslashEscapes)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        while (true)
        {
            while (i < text.Length && text[i] is ' ' or '\t' or ';')
            {
                i++;
            }

            if (i == text.Length)
            {
                return result;
            }

            var nameStart = i;
            while (i < text.Length && text[i] is not ('=' or ';'))
            {
                i++;
            }

            if (i == text.Length || text[i] != '=')
            {
                return null;
            }

            var name = text[nameStart..i].Trim(" \t").ToString().ToLowerInvariant();
            i++;
            while (i < text.Length && text[i] is ' ' or '\t')
            {
                i++;
            }

            string value;
            if (i < text.Length && text[i] == '"')
            {
                i++;
                var builder = new StringBuilder();
                while (true)
                {
                    if (i == text.Length)
                    {
                        return null;
                    }

                    var c = text[i++];
                    if (c == '"')
                    {
                        break;
                    }

                    if (backslashEscapes && c == '\\' && i < text.Length)
                    {
                        c = text[i++];
                    }

                    builder.Append(c);
                }

                value = builder.ToString();
            }
            else
            {
                var valueStart = i;
                while (i < text.Length && text[i] != ';')
                {
                    i++;
                }

                value = text[valueStart..i].Trim(" \t").ToString();
            }

            if (name.Length == 0)
            {
                return null;
            }

            result.TryAdd(name, value);
        }
    }
}
