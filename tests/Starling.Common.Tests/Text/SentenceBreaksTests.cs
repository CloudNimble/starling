// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Common.Text;
using Starling.Spec;

namespace Starling.Common.Tests.Text;

[TestClass]
public sealed class SentenceBreaksTests
{
    private static List<int> Boundaries(string text)
    {
        var boundaries = new List<int>();
        SentenceBreaks.Find(text, boundaries);
        return boundaries;
    }

    [SpecFact]
    [Spec("uax29", "https://www.unicode.org/reports/tr29/#Sentence_Boundary_Rules", "5.1")]
    [DataRow("", new[] { 0 })]
    [DataRow("One. Two.", new[] { 0, 5, 9 })]
    [DataRow("He said \"Stop!\" Then left.", new[] { 0, 16, 26 })]
    [DataRow("Pi is 3.14 today.", new[] { 0, 17 })]
    [DataRow("See U.S.A. today.", new[] { 0, 17 })]
    [DataRow("etc. and more.", new[] { 0, 14 })]
    [DataRow("Stop. Go", new[] { 0, 6, 8 })]
    [DataRow("Wait?! Yes.", new[] { 0, 7, 11 })]
    [DataRow("Line\r\nNext", new[] { 0, 6, 10 })]
    [DataRow("A\u2029B", new[] { 0, 2, 3 })]
    [DataRow("Go.\u0301 Now", new[] { 0, 5, 8 })]
    public void Boundaries_follow_the_sentence_rules(string text, int[] expected)
    {
        Boundaries(text).Should().Equal(expected);
    }
}
