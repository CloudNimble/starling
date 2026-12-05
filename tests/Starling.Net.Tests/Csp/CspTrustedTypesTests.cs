// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Net.Csp;
using Starling.Spec;
using Origin = global::Starling.Url.Origin;
using UrlParser = global::Starling.Url.UrlParser;

namespace Starling.Net.Tests.Csp;

[TestClass]
public sealed class CspTrustedTypesTests
{
    private const string Spec = "trusted-types";
    private const string Base = "https://w3c.github.io/trusted-types/dist/spec/";

    [SpecFact]
    [Spec(Spec, Base + "#does-sink-require-trusted-types", "4.2.4 Does sink type require trusted types?")]
    public void Only_a_script_group_directive_requires_trusted_types_and_report_only_counts_when_asked()
    {
        List("img-src 'none'").RequiresTrustedTypes(includeReportOnly: true).Should().BeFalse();
        List("require-trusted-types-for 'other'").RequiresTrustedTypes(includeReportOnly: true).Should().BeFalse();
        List("require-trusted-types-for 'script'").RequiresTrustedTypes(includeReportOnly: false).Should().BeTrue();

        var reportOnly = new CspList(Self(), [Policy("require-trusted-types-for 'script'", CspDisposition.Report)]);
        reportOnly.RequiresTrustedTypes(includeReportOnly: true).Should().BeTrue();
        reportOnly.RequiresTrustedTypes(includeReportOnly: false).Should().BeFalse();
    }

    [SpecFact]
    [Spec(Spec, Base + "#should-block-sink-type-mismatch", "4.2.5 Should sink type mismatch violation be blocked by Content Security Policy?")]
    public void A_sink_violation_names_the_sink_and_the_first_40_characters_of_the_input()
    {
        var list = new CspList(Self(), [
            Policy("require-trusted-types-for 'script'", CspDisposition.Enforce),
            Policy("img-src 'none'", CspDisposition.Enforce),
            Policy("require-trusted-types-for 'script'", CspDisposition.Report),
        ]);

        var verdict = list.CheckTrustedTypesSink("Element innerHTML", new string('a', 45));

        verdict.Blocked.Should().BeTrue();
        verdict.Violations.Select(v => (v.EffectiveDirective, v.Resource.BlockedUri, v.Sample, v.Policy.Disposition)).Should().Equal(
            ("require-trusted-types-for", "trusted-types-sink", "Element innerHTML|" + new string('a', 40), CspDisposition.Enforce),
            ("require-trusted-types-for", "trusted-types-sink", "Element innerHTML|" + new string('a', 40), CspDisposition.Report));
    }

    [SpecFact]
    [Spec(Spec, Base + "#should-block-sink-type-mismatch", "4.2.5 Should sink type mismatch violation be blocked by Content Security Policy?")]
    public void A_Function_sample_drops_the_generated_function_header()
    {
        var list = List("require-trusted-types-for 'script'");

        list.CheckTrustedTypesSink("Function", "function anonymous(a\n) {\nreturn a\n}").Violations.Single().Sample
            .Should().Be("Function|(a\n) {\nreturn a\n}");
        list.CheckTrustedTypesSink("Function", "async function* anonymous(\n) {\n\n}").Violations.Single().Sample
            .Should().Be("Function|(\n) {\n\n}");
        list.CheckTrustedTypesSink("eval", "function anonymous() {}").Violations.Single().Sample
            .Should().Be("eval|function anonymous() {}");
    }

    [SpecFact]
    [Spec(Spec, Base + "#should-block-sink-type-mismatch", "4.2.5 Should sink type mismatch violation be blocked by Content Security Policy?")]
    public void A_report_only_sink_violation_does_not_block()
    {
        var list = new CspList(Self(), [Policy("require-trusted-types-for 'script'", CspDisposition.Report)]);

        var verdict = list.CheckTrustedTypesSink("Element innerHTML", "<b>");

        verdict.Blocked.Should().BeFalse();
        verdict.Violations.Should().ContainSingle();
    }

    [SpecFact]
    [Spec("csp", "https://w3c.github.io/webappsec-csp/#can-compile-strings", "4.4.1 EnsureCSPDoesNotBlockStringCompilation")]
    public void Trusted_types_eval_allows_eval_only_while_an_enforced_policy_requires_trusted_types()
    {
        List("script-src 'trusted-types-eval'; require-trusted-types-for 'script'").CheckEval("1").Blocked.Should().BeFalse();
        List("script-src 'trusted-types-eval'").CheckEval("1").Blocked.Should().BeTrue();

        var reportOnlyRequirement = new CspList(Self(), [
            Policy("script-src 'trusted-types-eval'", CspDisposition.Enforce),
            Policy("require-trusted-types-for 'script'", CspDisposition.Report),
        ]);
        reportOnlyRequirement.CheckEval("1").Blocked.Should().BeTrue();
    }

    private static CspList List(string policy) => new(Self(), [Policy(policy, CspDisposition.Enforce)]);

    private static ContentSecurityPolicy Policy(string text, CspDisposition disposition) =>
        ContentSecurityPolicy.Parse(text, disposition, CspSource.Header);

    private static CspSelfOrigin Self()
    {
        var parsed = UrlParser.Parse("https://site.example/").Value;
        return CspSelfOrigin.Of(Origin.Of(parsed), parsed);
    }
}
