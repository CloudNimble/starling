// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Js.Hosting;
using Starling.Spec;

namespace Starling.Engine.Tests;

[TestClass]
public sealed class DeclarativeRefreshTests
{
    [TestMethod]
    [DataRow("5", 5L, null)]
    [DataRow("  0  ", 0L, null)]
    [DataRow("3.9; url=/next", 3L, "/next")]
    [DataRow(".5,/next", 0L, "/next")]
    [DataRow("1; URL = 'quoted page' trailing", 1L, "quoted page")]
    [DataRow("1;url=\"unterminated", 1L, "unterminated")]
    [DataRow("2 /plain", 2L, "/plain")]
    [DataRow("2; urlish", 2L, "urlish")]
    [DataRow("99999999999999999999999; url=/far", long.MaxValue, "/far")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics.html#shared-declarative-refresh-steps", "4.2.5.3")]
    public void Parses_the_delay_and_url(string input, long seconds, string? url)
    {
        DeclarativeRefresh.Parse(input).Should().Be(new DeclarativeRefresh(seconds, url));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("url=/next")]
    [DataRow("-1; url=/next")]
    [DataRow("5x")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/semantics.html#shared-declarative-refresh-steps", "4.2.5.3")]
    public void Rejects_values_that_do_not_start_with_a_delay(string input)
    {
        DeclarativeRefresh.Parse(input).Should().BeNull();
    }
}
