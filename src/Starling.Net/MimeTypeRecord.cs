// SPDX-License-Identifier: Apache-2.0
using System.Buffers;

namespace Starling.Net;

/// <summary>A parsed MIME type (<see href="https://mimesniff.spec.whatwg.org/#mime-type-representation"/>).
/// Type, subtype and parameter names are ASCII lowercase.</summary>
public sealed class MimeTypeRecord
{
    private static readonly SearchValues<char> TokenCodePoints =
        SearchValues.Create("!#$%&'*+-.^_`|~0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

    private readonly Dictionary<string, string> _parameters;

    private MimeTypeRecord(string type, string subtype, Dictionary<string, string> parameters)
    {
        Type = type;
        Subtype = subtype;
        _parameters = parameters;
    }

    public string Type { get; }
    public string Subtype { get; }
    public string Essence => Type + "/" + Subtype;
    public IReadOnlyDictionary<string, string> Parameters => _parameters;

    /// <summary>"serialize a MIME type".</summary>
    public string Serialize()
    {
        var text = new System.Text.StringBuilder(Essence);
        foreach (var (name, value) in _parameters)
        {
            text.Append(';').Append(name).Append('=');
            if (IsToken(value))
            {
                text.Append(value);
                continue;
            }

            text.Append('"');
            foreach (char ch in value)
            {
                if (ch is '"' or '\\')
                {
                    text.Append('\\');
                }

                text.Append(ch);
            }

            text.Append('"');
        }

        return text.ToString();
    }

    /// <summary>"parse a MIME type"; null on failure.</summary>
    public static MimeTypeRecord? Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = input.AsSpan().Trim("\t\n\r ");
        int slash = text.IndexOf('/');
        if (slash < 0)
        {
            return null;
        }

        var type = text[..slash];
        var rest = text[(slash + 1)..];
        int semicolon = rest.IndexOf(';');
        var subtype = (semicolon < 0 ? rest : rest[..semicolon]).TrimEnd("\t\n\r ");
        if (!IsToken(type) || !IsToken(subtype))
        {
            return null;
        }

        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        int position = semicolon < 0 ? rest.Length : semicolon;
        while (position < rest.Length)
        {
            position++;
            while (position < rest.Length && rest[position] is '\t' or '\n' or '\r' or ' ')
            {
                position++;
            }

            int nameStart = position;
            while (position < rest.Length && rest[position] is not (';' or '='))
            {
                position++;
            }

            string name = rest[nameStart..position].ToString().ToLowerInvariant();
            if (position < rest.Length && rest[position] == ';')
            {
                continue;
            }

            position++;
            if (position >= rest.Length)
            {
                break;
            }

            string value;
            if (rest[position] == '"')
            {
                value = CollectQuotedString(rest, ref position);
                while (position < rest.Length && rest[position] != ';')
                {
                    position++;
                }
            }
            else
            {
                int valueStart = position;
                while (position < rest.Length && rest[position] != ';')
                {
                    position++;
                }

                value = rest[valueStart..position].TrimEnd("\t\n\r ").ToString();
                if (value.Length == 0)
                {
                    continue;
                }
            }

            if (name.Length > 0 && IsToken(name) && IsQuotedStringTokens(value))
            {
                parameters.TryAdd(name, value);
            }
        }

        return new MimeTypeRecord(type.ToString().ToLowerInvariant(), subtype.ToString().ToLowerInvariant(), parameters);
    }

    private static bool IsToken(ReadOnlySpan<char> value) => !value.IsEmpty && !value.ContainsAnyExcept(TokenCodePoints);

    private static bool IsQuotedStringTokens(string value)
    {
        foreach (char ch in value)
        {
            if (ch != '\t' && (ch < 0x20 || ch == 0x7F || ch > 0xFF))
            {
                return false;
            }
        }

        return true;
    }

    // Fetch "collect an HTTP quoted string" with the extract-value flag set.
    private static string CollectQuotedString(ReadOnlySpan<char> input, ref int position)
    {
        var value = new System.Text.StringBuilder();
        position++;
        while (true)
        {
            while (position < input.Length && input[position] is not ('"' or '\\'))
            {
                value.Append(input[position++]);
            }

            if (position >= input.Length)
            {
                break;
            }

            char quoteOrBackslash = input[position++];
            if (quoteOrBackslash == '\\')
            {
                if (position >= input.Length)
                {
                    value.Append('\\');
                    break;
                }

                value.Append(input[position++]);
            }
            else
            {
                break;
            }
        }

        return value.ToString();
    }
}
