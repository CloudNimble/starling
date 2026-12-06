// SPDX-License-Identifier: Apache-2.0
using System.Globalization;
using System.Text;
using AwesomeAssertions;
using Starling.Common.Text;
using Starling.Spec;

namespace Starling.Common.Tests.Text;

[TestClass]
public sealed class UnicodeSegmentationConformanceTests
{
    [SpecFact]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Grapheme_Cluster_Boundary_Rules", "3.1.1")]
    public void Grapheme_boundaries_match_the_unicode_test_file()
        => Check("GraphemeBreakTest.txt", 766, GraphemeBreaks.Next, GraphemeBreaks.IsBoundary, GraphemeBreaks.Following, GraphemeBreaks.Preceding);

    [SpecFact]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Word_Boundary_Rules", "4.1.1")]
    public void Word_boundaries_match_the_unicode_test_file()
        => Check("WordBreakTest.txt", 1944, WordBreaks.Next, WordBreaks.IsBoundary, WordBreaks.Following, WordBreaks.Preceding);

    [SpecFact]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Sentence_Boundary_Rules", "5.1.1")]
    public void Sentence_boundaries_match_the_unicode_test_file()
        => Check("SentenceBreakTest.txt", 512, SentenceBreaks.Next, SentenceBreaks.IsBoundary, SentenceBreaks.Following, SentenceBreaks.Preceding);

    private delegate int Step(ReadOnlySpan<char> text, int offset);

    private delegate bool Test(ReadOnlySpan<char> text, int index);

    // Each case is checked by forward iteration, by IsBoundary at every offset, and by Following and Preceding
    // from every offset, so the random-access resynchronisation is held to the same data.
    private static void Check(string file, int caseCount, Step next, Test isBoundary, Step following, Step preceding)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "testdata", "spec", "unicode", file);
        var failures = new List<string>();
        var cases = 0;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            cases++;
            var (text, expected) = Parse(line);
            var iterated = new List<int> { 0 };
            for (var b = 0; b < text.Length;)
            {
                b = next(text, b);
                iterated.Add(b);
            }

            var tested = new List<int>();
            for (var i = 0; i <= text.Length; i++)
            {
                if (isBoundary(text, i))
                {
                    tested.Add(i);
                }
            }

            var random = true;
            for (var i = 0; i <= text.Length; i++)
            {
                var after = expected.FirstOrDefault(b => b > i, text.Length);
                var before = expected.LastOrDefault(b => b < i, 0);
                random &= following(text, i) == after && preceding(text, i) == before;
            }

            if (!iterated.SequenceEqual(expected) || !tested.SequenceEqual(expected) || !random)
            {
                failures.Add($"{line} => next {string.Join(',', iterated)}; isBoundary {string.Join(',', tested)}; random {random}");
            }
        }

        cases.Should().Be(caseCount);
        failures.Should().BeEmpty();
    }

    private static (string Text, List<int> Boundaries) Parse(string line)
    {
        var text = new StringBuilder();
        var boundaries = new List<int>();
        foreach (var token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "÷")
            {
                boundaries.Add(text.Length);
            }
            else if (token != "×")
            {
                var code = int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (code is >= 0xD800 and <= 0xDFFF)
                {
                    text.Append((char)code);
                }
                else
                {
                    text.Append(char.ConvertFromUtf32(code));
                }
            }
        }

        return (text.ToString(), boundaries);
    }
}
