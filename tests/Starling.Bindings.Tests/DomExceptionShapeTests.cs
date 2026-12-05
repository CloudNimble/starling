// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
[Spec("webidl", "https://webidl.spec.whatwg.org/#idl-DOMException", "2.8.1 DOMException")]
public sealed class DomExceptionShapeTests
{
    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run("function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }\n" + script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    public void Name_message_and_code_are_prototype_accessors_over_an_error_prototype()
    {
        Run("""
            var e = new DOMException('gone', 'NotFoundError');
            var p = DOMException.prototype;
            log([Object.getOwnPropertyNames(e).join('/'), Object.getPrototypeOf(p) === Error.prototype, e instanceof Error].join());
            log(['name', 'message', 'code'].map(function (n) {
                var d = Object.getOwnPropertyDescriptor(p, n);
                return typeof d.get + ':' + d.set + ':' + d.enumerable + ':' + d.configurable;
            }).join());
            log([e.name, e.message, e.code, String(e), Object.prototype.toString.call(e), Object.hasOwn(p, 'toString')].join());
            log([code(function () { return p.name; }), code(function () { return Object.getOwnPropertyDescriptor(p, 'code').get.call({}); })].join());
            var d = new DOMException();
            log([d.name, JSON.stringify(d.message), d.code].join());
            """).Should().Equal(
                ",true,true",
                "function:undefined:true:true,function:undefined:true:true,function:undefined:true:true",
                "NotFoundError,gone,8,NotFoundError: gone,[object DOMException],false",
                "TypeError,TypeError",
                "Error,\"\",0");
    }

    [SpecFact]
    public void Thrown_exceptions_have_the_same_shape()
    {
        Run("""
            var thrown;
            try { document.createElement('1'); } catch (e) { thrown = e; }
            log([thrown instanceof DOMException, thrown.name, thrown.code, Object.getOwnPropertyNames(thrown).indexOf('name')].join());
            """).Should().Equal("true,InvalidCharacterError,5,-1");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/structured-data.html#structuredclone", "2.7.3 structuredClone")]
    public void Structured_clone_keeps_name_and_message()
    {
        Run("""
            var copy = structuredClone(new DOMException('m', 'AbortError'));
            log([copy instanceof DOMException, copy.name, copy.message, copy.code].join());
            var quota = structuredClone(new QuotaExceededError('q', { quota: 5, requested: 9 }));
            log([quota instanceof QuotaExceededError, quota.name, quota.message, quota.quota, quota.requested].join());
            """).Should().Equal("true,AbortError,m,20", "true,QuotaExceededError,q,5,9");
    }
}
