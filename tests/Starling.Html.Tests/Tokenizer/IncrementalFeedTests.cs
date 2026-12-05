// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Html.Tokenizer;
using Starling.Spec;

namespace Starling.Html.Tests.Tokenizer;

/// <summary>document.write can split markup anywhere. A tokenizer fed one
/// character at a time must emit the tokens a single feed emits.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/parsing.html#tokenization", "13.2.5")]
public sealed class IncrementalFeedTests
{
    [SpecFact]
    [DataRow("a &amp; b &lt;c&gt;")]
    [DataRow("&notin; &noti; &not x")]
    [DataRow("&amp")]
    [DataRow("&#x41;&#66;")]
    [DataRow("<a href='x&amp;y' title=\"&notit\">t</a>")]
    [DataRow("<!-- c --><!DOCTYPE html><!x>")]
    [DataRow("<p class=a>text</p><br/>")]
    public void Character_by_character_feed_matches_a_single_feed(string input)
    {
        var oneShot = new HtmlTokenizer();
        oneShot.Feed(input);
        oneShot.EndOfInput();

        var split = new HtmlTokenizer();
        var tokens = new List<HtmlToken>();
        foreach (var ch in input)
        {
            split.Feed([ch]);
            Drain(split, tokens);
        }

        split.EndOfInput();
        Drain(split, tokens);

        var expected = new List<HtmlToken>();
        Drain(oneShot, expected);
        tokens.Should().Equal(expected);
    }

    private static void Drain(HtmlTokenizer tokenizer, List<HtmlToken> tokens)
    {
        while (tokenizer.ReadToken() is { } token)
        {
            tokens.Add(token);
        }
    }
}
