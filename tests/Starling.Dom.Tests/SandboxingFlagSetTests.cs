// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Dom.Tests;

[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#parse-a-sandboxing-directive", "7.1.5")]
public sealed class SandboxingFlagSetTests
{
    private static readonly SandboxingFlag[] AllFlags = [.. Enum.GetValues<SandboxingFlag>().Where(static flag => flag != SandboxingFlag.Unknown)];

    [SpecFact]
    public void An_empty_directive_sets_every_flag()
    {
        var flags = SandboxingFlagSet.Parse(" \t\n");

        AllFlags.Where(flag => !flags.Has(flag)).Should().BeEmpty();
    }

    [SpecFact]
    public void Keywords_match_case_insensitively_and_unknown_tokens_are_ignored()
    {
        var flags = SandboxingFlagSet.Parse("ALLOW-Scripts\fbogus allow-same-origin\rallow-scripts-x");

        AllFlags.Where(flag => !flags.Has(flag)).Should().Equal(SandboxingFlag.Origin, SandboxingFlag.Scripts, SandboxingFlag.AutomaticFeatures);
    }

    [SpecFact]
    public void Navigation_and_document_domain_flags_are_always_set()
    {
        var flags = SandboxingFlagSet.Parse(string.Join(' ',
            "allow-downloads allow-forms allow-modals allow-orientation-lock allow-pointer-lock allow-popups",
            "allow-popups-to-escape-sandbox allow-presentation allow-same-origin allow-scripts allow-top-navigation"));

        AllFlags.Where(flags.Has).Should().Equal(SandboxingFlag.Navigation, SandboxingFlag.DocumentDomain);
    }

    [TestMethod]
    [DataRow("allow-top-navigation", false, false, false)]
    [DataRow("allow-top-navigation-by-user-activation", true, false, true)]
    [DataRow("allow-popups", true, true, false)]
    [DataRow("allow-top-navigation-to-custom-protocols", true, true, false)]
    [DataRow("", true, true, true)]
    public void Top_navigation_keywords_lift_their_own_flags(
        string directive, bool withoutActivation, bool withActivation, bool customProtocols)
    {
        var flags = SandboxingFlagSet.Parse(directive);

        flags.Has(SandboxingFlag.TopLevelNavigationWithoutUserActivation).Should().Be(withoutActivation);
        flags.Has(SandboxingFlag.TopLevelNavigationWithUserActivation).Should().Be(withActivation);
        flags.Has(SandboxingFlag.CustomProtocolsNavigation).Should().Be(customProtocols);
    }

    [SpecFact]
    public void A_union_keeps_the_flags_of_both_sets()
    {
        var union = SandboxingFlagSet.Parse("allow-scripts").Union(SandboxingFlagSet.Parse("allow-same-origin allow-scripts"));

        union.Should().Be(SandboxingFlagSet.Parse("allow-scripts"));
        SandboxingFlagSet.None.Union(union).Should().Be(union);
        SandboxingFlagSet.None.IsEmpty.Should().BeTrue();
        SandboxingFlagSet.None.Has(SandboxingFlag.Unknown).Should().BeFalse();
    }

    [SpecFact]
    public void A_large_directive_parses_in_one_pass()
    {
        var directive = string.Concat(Enumerable.Repeat("allow-x ", 500_000)) + "allow-scripts";

        SandboxingFlagSet.Parse(directive).Has(SandboxingFlag.Scripts).Should().BeFalse();
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/iframe-embed-object.html#attr-iframe-sandbox", "4.8.5")]
    public void Iframe_sandbox_supports_the_keywords_whose_restrictions_are_enforced()
    {
        var iframe = new Document { IsHtml = true }.CreateElement("iframe");
        var sandbox = iframe.TokenListFor("sandbox");

        string[] tokens = ["allow-scripts", "ALLOW-SAME-ORIGIN", "allow-forms", "allow-top-navigation",
            "allow-top-navigation-by-user-activation", "allow-popups", "allow-modals", "allow-downloads", "bogus"];
        tokens.Where(sandbox.Supports).Should().Equal(tokens[..5]);
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsers.html#sandboxed-origin-browsing-context-flag", "7.1.5")]
    public void A_document_gets_one_opaque_origin_when_the_origin_flag_is_first_applied()
    {
        var document = new Document();
        document.ApplySandboxingFlags(SandboxingFlagSet.Parse("allow-same-origin"));
        document.SandboxedOrigin.Should().BeNull();

        document.ApplySandboxingFlags(SandboxingFlagSet.Parse("allow-scripts"));
        var origin = document.SandboxedOrigin;
        document.ApplySandboxingFlags(SandboxingFlagSet.Parse(""));

        origin.Should().NotBeNull();
        origin!.IsOpaque.Should().BeTrue();
        document.SandboxedOrigin.Should().BeSameAs(origin);
        document.ActiveSandboxingFlags.Should().Be(SandboxingFlagSet.Parse(""));
    }
}
