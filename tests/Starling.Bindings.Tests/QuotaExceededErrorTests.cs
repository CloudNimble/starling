// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class QuotaExceededErrorTests
{
    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#quotaexceedederror", "2.8.3 QuotaExceededError")]
    public void Constructor_sets_name_message_quota_and_requested()
    {
        using var page = new SessionPage();
        page.Run("""
            var e = new QuotaExceededError('full', { quota: 10, requested: 12 });
            var bare = new QuotaExceededError();
            log([e instanceof QuotaExceededError, e instanceof DOMException, e.name, e.message, e.code,
                 e.quota, e.requested, String(e), Object.prototype.toString.call(e),
                 bare.message === '', String(bare.quota), String(bare.requested), String(new QuotaExceededError('x', { quota: 3 }).requested),
                 Object.getPrototypeOf(QuotaExceededError) === DOMException, QuotaExceededError.length,
                 new QuotaExceededError('x', { quota: 5, requested: 5 }).requested].join('|'));
            """);

        page.Log.Should().Equal("true|true|QuotaExceededError|full|22|10|12|QuotaExceededError: full|[object QuotaExceededError]|true|null|null|null|true|0|5");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#quotaexceedederror", "2.8.3 QuotaExceededError")]
    public void Constructor_rejects_negative_inverted_and_non_finite_sizes()
    {
        using var page = new SessionPage();
        page.Run("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.constructor.name; } }
            var getter = Object.getOwnPropertyDescriptor(QuotaExceededError.prototype, 'quota').get;
            log([err(() => new QuotaExceededError('', { quota: -1 })),
                 err(() => new QuotaExceededError('', { requested: -1 })),
                 err(() => new QuotaExceededError('', { quota: 5, requested: 4 })),
                 err(() => new QuotaExceededError('', { quota: NaN })),
                 err(() => new QuotaExceededError('', 1)),
                 err(() => QuotaExceededError()),
                 err(() => getter.call(new DOMException('', 'QuotaExceededError'))),
                 err(() => structuredClone(new QuotaExceededError()))].join('|'));
            """);

        page.Log.Should().Equal("RangeError|RangeError|RangeError|TypeError|TypeError|TypeError|TypeError|DOMException");
    }

    [SpecFact]
    [Spec("webcrypto", "https://w3c.github.io/webcrypto/#Crypto-method-getRandomValues", "10.1.1 getRandomValues")]
    public void Platform_quota_errors_are_QuotaExceededError_instances()
    {
        using var page = new SessionPage();
        page.Run("""
            try { crypto.getRandomValues(new Uint8Array(65537)); }
            catch (e) { log([e instanceof QuotaExceededError, e instanceof DOMException, e.name, e.code, String(e.quota), String(e.requested)].join('|')); }
            """);

        page.Log.Should().Equal("true|true|QuotaExceededError|22|null|null");
    }
}
