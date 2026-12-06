// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

/// <summary>A parsed <c>&lt;meta http-equiv=refresh&gt;</c> value. <see cref="Url"/> is the unresolved URL, or null
/// to refresh the document's own URL.</summary>
public sealed record DeclarativeRefresh(long Seconds, string? Url)
{
    /// <summary>The refresh of the first <c>&lt;meta http-equiv=refresh&gt;</c> with a content attribute in
    /// <paramref name="document"/>, or null when there is none or its value does not refresh.</summary>
    public static DeclarativeRefresh? Of(Starling.Dom.Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var element in document.DescendantElements())
        {
            if (element.LocalName == "meta" && element.GetAttribute("content") is { } content
                && string.Equals(element.GetAttribute("http-equiv")?.Trim(), "refresh", StringComparison.OrdinalIgnoreCase))
            {
                return Parse(content);
            }
        }

        return null;
    }

    /// <summary>HTML "shared declarative refresh steps", steps 1 to 11. Returns null for a value that does not
    /// refresh.</summary>
    public static DeclarativeRefresh? Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var position = 0;
        SkipWhitespace(input, ref position);
        var digitsStart = position;
        while (position < input.Length && char.IsAsciiDigit(input[position]))
        {
            position++;
        }

        long seconds = 0;
        if (position == digitsStart)
        {
            if (position >= input.Length || input[position] != '.')
            {
                return null;
            }
        }
        else if (!long.TryParse(input.AsSpan(digitsStart, position - digitsStart), out seconds))
        {
            seconds = long.MaxValue;
        }

        while (position < input.Length && (char.IsAsciiDigit(input[position]) || input[position] == '.'))
        {
            position++;
        }

        if (position >= input.Length)
        {
            return new DeclarativeRefresh(seconds, null);
        }

        if (input[position] is not (';' or ',') && !IsWhitespace(input[position]))
        {
            return null;
        }

        SkipWhitespace(input, ref position);
        if (position < input.Length && input[position] is ';' or ',')
        {
            position++;
        }

        SkipWhitespace(input, ref position);
        if (position >= input.Length)
        {
            return new DeclarativeRefresh(seconds, null);
        }

        var url = input[position..];
        var afterKeyword = position;
        if (input.Length - position >= 3 && string.Compare(input, position, "url", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
        {
            afterKeyword += 3;
            SkipWhitespace(input, ref afterKeyword);
            if (afterKeyword < input.Length && input[afterKeyword] == '=')
            {
                afterKeyword++;
                SkipWhitespace(input, ref afterKeyword);
                url = input[afterKeyword..];
            }
        }

        if (url.Length > 0 && url[0] is '"' or '\'')
        {
            var quote = url[0];
            var end = url.IndexOf(quote, 1);
            url = end < 0 ? url[1..] : url[1..end];
        }

        return new DeclarativeRefresh(seconds, url.TrimEnd(' ', '\t', '\n', '\f', '\r'));
    }

    private static bool IsWhitespace(char c) => c is ' ' or '\t' or '\n' or '\f' or '\r';

    private static void SkipWhitespace(string input, ref int position)
    {
        while (position < input.Length && IsWhitespace(input[position]))
        {
            position++;
        }
    }
}
