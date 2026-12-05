using System.Globalization;

namespace Starling.Engine;

/// <summary>
/// Minimal HTML <c>srcset</c> + <c>sizes</c> parser and source selector.
/// Implements the subset of <see href="https://html.spec.whatwg.org/multipage/images.html#image-candidate-string">
/// "Parse a srcset attribute"</see> and "Parse a sizes attribute" that the
/// engine needs to pick a candidate URL and its pixel density.
/// </summary>
/// <remarks>
/// <para>Supported:
/// <list type="bullet">
///   <item><c>srcset</c> candidates with bare URLs and <c>Nw</c> width descriptors.</item>
///   <item><c>x</c> pixel-density descriptors.</item>
///   <item>The <c>src</c> attribute as a <c>1x</c> candidate when no candidate is <c>1x</c> or uses a width descriptor.</item>
///   <item><c>sizes</c> as a comma-separated list of <c>(media-query) length</c>
///     pairs plus an optional bare default length. Only
///     <c>(min-width: Nx)</c> and <c>(max-width: Nx)</c> media queries are
///     evaluated against the viewport width; unknown queries are skipped.</item>
///   <item>Length units: px, em, rem, vw (relative to viewport width), pt.</item>
/// </list>
/// </para>
/// <para>A <c>w</c> candidate's density is its width over the source size. The selector
/// picks the lowest density at or above the device scale, or the highest density when none
/// reaches it. The image's density-corrected natural size is its bitmap size divided by the
/// selected density, so a 200×200 bitmap chosen as <c>2x</c> lays out at 100×100 CSS px.
/// Without <c>sizes</c>, <c>w</c> candidates have no source size: the widest is
/// picked at density 1.</para>
/// </remarks>
internal static class Srcset
{
    internal readonly record struct Candidate(string Url, double Width, double Density);

    /// <summary>
    /// Pick an image source for the element and return its URL and pixel density.
    /// <paramref name="fallbackSrc"/> is the verbatim <c>src</c> attribute, returned at density 1
    /// when no usable srcset is present. <paramref name="deviceScale"/> is device pixels per CSS pixel.
    /// </summary>
    public static (string Url, double Density) Select(
        string? srcset, string? sizes, string? fallbackSrc,
        double viewportWidthCssPx, double fontSizeCssPx, double deviceScale)
    {
        var candidates = Parse(srcset);
        if (candidates.Count == 0)
        {
            return (fallbackSrc ?? string.Empty, 1);
        }

        if (!string.IsNullOrEmpty(fallbackSrc) && !candidates.Exists(static c => c.Width > 0 || c.Density == 1))
        {
            candidates.Add(new Candidate(fallbackSrc, 0, 1));
        }

        var sourceSize = ParseSourceSize(sizes, viewportWidthCssPx, fontSizeCssPx);
        if (PickCandidate(candidates, sourceSize, deviceScale) is not { } picked)
        {
            return (fallbackSrc ?? string.Empty, 1);
        }

        return (picked.Candidate.Url, picked.Density);
    }

    /// <summary>The most candidates one srcset yields. Later ones are ignored.</summary>
    public const int MaxCandidates = 1000;

    /// <summary>
    /// Parse a srcset attribute into candidate descriptors. Each candidate is
    /// a URL plus either a width descriptor (<c>Nw</c>, in source-bitmap
    /// pixels) or a density descriptor (<c>Nx</c>). Defaults to density 1.0
    /// when neither is provided.
    /// </summary>
    public static List<Candidate> Parse(string? srcset)
    {
        var list = new List<Candidate>();
        if (string.IsNullOrWhiteSpace(srcset))
        {
            return list;
        }

        // Split on commas, but respect URLs that may contain commas — the
        // HTML spec's tokenizer is whitespace-driven; we approximate by
        // splitting on ", " (comma followed by whitespace) which works for
        // virtually all real-world srcset values including the Cloudinary-
        // style ones we care about.
        foreach (var raw in SplitCandidates(srcset))
        {
            // A hostile srcset cannot make selection hold or scan an unbounded list.
            if (list.Count == MaxCandidates)
            {
                break;
            }

            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            // Last whitespace separates URL from descriptor (if any).
            var lastWs = LastWhitespace(trimmed);
            string url; string? descriptor;
            if (lastWs < 0 || IsDescriptor(trimmed.AsSpan(lastWs + 1)) is false)
            {
                url = trimmed;
                descriptor = null;
            }
            else
            {
                url = trimmed[..lastWs].TrimEnd();
                descriptor = trimmed[(lastWs + 1)..];
            }

            if (url.Length == 0)
            {
                continue;
            }

            double w = 0, d = 1.0;
            if (descriptor is { Length: > 0 })
            {
                var unit = descriptor[^1];
                var numText = descriptor[..^1];
                if (!double.TryParse(numText, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                {
                    continue;
                }

                if (unit is 'w' or 'W')
                {
                    w = n;
                }
                else if (unit is 'x' or 'X')
                {
                    d = n;
                }
                else
                {
                    continue;
                }
            }
            list.Add(new Candidate(url, w, d));
        }
        return list;
    }

    private static IEnumerable<string> SplitCandidates(string srcset)
    {
        var start = 0;
        for (var i = 0; i < srcset.Length; i++)
        {
            if (srcset[i] != ',')
            {
                continue;
            }
            // Treat as separator only when followed by whitespace or end.
            if (i + 1 < srcset.Length && !char.IsWhiteSpace(srcset[i + 1]))
            {
                continue;
            }

            yield return srcset[start..i];
            start = i + 1;
        }
        if (start < srcset.Length)
        {
            yield return srcset[start..];
        }
    }

    private static int LastWhitespace(string s)
    {
        for (var i = s.Length - 1; i >= 0; i--)
        {
            if (char.IsWhiteSpace(s[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsDescriptor(ReadOnlySpan<char> token)
    {
        if (token.Length < 2)
        {
            return false;
        }

        var tail = token[^1];
        if (tail is not ('w' or 'W' or 'x' or 'X'))
        {
            return false;
        }

        return double.TryParse(token[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    /// <summary>
    /// Evaluate <paramref name="sizes"/> against the viewport, returning the
    /// resulting source-size length in CSS pixels. Returns 0 when sizes is
    /// empty or no clause matches and there is no default bare length.
    /// </summary>
    public static double ParseSourceSize(string? sizes, double viewportWidthCssPx, double fontSizeCssPx)
    {
        if (string.IsNullOrWhiteSpace(sizes))
        {
            return 0;
        }

        foreach (var raw in sizes.Split(','))
        {
            var clause = raw.Trim();
            if (clause.Length == 0)
            {
                continue;
            }

            // Either "<media-query> <length>" or bare "<length>".
            string lengthPart;
            if (clause[0] == '(')
            {
                var close = clause.IndexOf(')');
                if (close < 0)
                {
                    continue;
                }

                var query = clause[1..close].Trim();
                lengthPart = clause[(close + 1)..].Trim();
                if (!EvaluateMediaQuery(query, viewportWidthCssPx, fontSizeCssPx))
                {
                    continue;
                }
            }
            else
            {
                lengthPart = clause;
            }
            if (ResolveLengthCssPx(lengthPart, viewportWidthCssPx, fontSizeCssPx) is { } px && px > 0)
            {
                return px;
            }
        }
        return 0;
    }

    private static bool EvaluateMediaQuery(string query, double viewportWidth, double fontSize)
    {
        var colon = query.IndexOf(':');
        if (colon < 0)
        {
            return false;
        }

        var feature = query[..colon].Trim().ToLowerInvariant();
        var value = query[(colon + 1)..].Trim();
        if (ResolveLengthCssPx(value, viewportWidth, fontSize) is not { } px)
        {
            return false;
        }

        return feature switch
        {
            "min-width" => viewportWidth >= px,
            "max-width" => viewportWidth <= px,
            _ => false,
        };
    }

    private static double? ResolveLengthCssPx(string raw, double viewportWidth, double fontSize)
    {
        raw = raw.Trim();
        if (raw.Length == 0)
        {
            return null;
        }

        string num; string unit;
        var unitStart = raw.Length;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (!(char.IsDigit(c) || c == '.' || c == '-' || c == '+'))
            {
                unitStart = i;
                break;
            }
        }
        num = raw[..unitStart];
        unit = raw[unitStart..].Trim().ToLowerInvariant();

        if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
        {
            return null;
        }

        return unit switch
        {
            "" or "px" => n,
            "em" or "rem" => n * fontSize,
            "vw" => n * viewportWidth / 100.0,
            "pt" => n * 96.0 / 72.0,
            _ => null,
        };
    }

    private static (Candidate Candidate, double Density)? PickCandidate(
        List<Candidate> candidates, double sourceSize, double deviceScale)
    {
        // The HTML standard leaves the choice to the user agent. Chromium and Firefox take the
        // fewest pixels that still cover the device scale.
        (Candidate Candidate, double Density)? lowestCovering = null;
        (Candidate Candidate, double Density)? densest = null;
        Candidate? widest = null;
        foreach (var c in candidates)
        {
            if (c.Width > 0)
            {
                if (widest is null || c.Width > widest.Value.Width)
                {
                    widest = c;
                }

                if (sourceSize <= 0)
                {
                    continue;
                }
            }

            var density = c.Width > 0 ? c.Width / sourceSize : c.Density;
            if (density <= 0)
            {
                continue;
            }

            if (density >= deviceScale && (lowestCovering is null || density < lowestCovering.Value.Density))
            {
                lowestCovering = (c, density);
            }

            if (densest is null || density > densest.Value.Density)
            {
                densest = (c, density);
            }
        }

        return lowestCovering ?? densest ?? (widest is { } w ? (w, 1.0) : null);
    }
}
