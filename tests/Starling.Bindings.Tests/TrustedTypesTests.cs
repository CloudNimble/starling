// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class TrustedTypesTests
{
    private const string Spec = "trusted-types";
    private const string Base = "https://w3c.github.io/trusted-types/dist/spec/";

    [SpecFact]
    [Spec(Spec, Base + "#create-a-trusted-type-algorithm", "3.2 Create a Trusted Type")]
    public void A_policy_creates_trusted_values_from_its_callbacks()
    {
        using var page = new SessionPage();
        page.Run("""
            var policy = trustedTypes.createPolicy('p', {
                createHTML: function (input, extra) { return input.toUpperCase() + (extra === undefined ? '' : extra); },
                createScriptURL: function (input) { return input + '?checked'; },
                createScript: function () { return null; },
            });
            var html = policy.createHTML('<b>', '!');
            var url = policy.createScriptURL('https://a.test/x.js');
            var script = policy.createScript('alert(1)');
            log([policy instanceof TrustedTypePolicy, policy.name, html instanceof TrustedHTML, String(html), html.toJSON(),
                 JSON.stringify({ h: html }), String(url), JSON.stringify(script), trustedTypes.isHTML(html), trustedTypes.isHTML('<b>'),
                 trustedTypes.isScript(script), trustedTypes.isScriptURL(url), trustedTypes.isHTML(Object.create(TrustedHTML.prototype)),
                 trustedTypes.isHTML(trustedTypes.emptyHTML), String(trustedTypes.emptyScript) === ''].join('|'));
            """);

        page.Log.Should().Equal("true|p|true|<B>!|<B>!|{\"h\":\"<B>!\"}|https://a.test/x.js?checked|\"\"|true|false|true|true|false|true|true");
    }

    [SpecFact]
    [Spec(Spec, Base + "#create-trusted-type-policy-algorithm", "3.1 Create a Trusted Type Policy")]
    public void Policies_reject_missing_callbacks_and_a_second_default()
    {
        using var page = new SessionPage();
        page.Run("""
            function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }
            var empty = trustedTypes.createPolicy('empty');
            var throwing = trustedTypes.createPolicy('throwing', { createHTML: function () { throw new RangeError('no'); } });
            log([String(trustedTypes.defaultPolicy), code(function () { empty.createHTML('x'); }),
                 code(function () { throwing.createHTML('x'); }),
                 code(function () { trustedTypes.createPolicy('bad', { createHTML: 5 }); }),
                 code(function () { trustedTypes.createPolicy('empty'); }),
                 code(function () { trustedTypes.createPolicy('default'); }),
                 trustedTypes.defaultPolicy.name, code(function () { trustedTypes.createPolicy('default'); }),
                 code(function () { new TrustedHTML(); }), code(function () { new TrustedTypePolicyFactory(); }),
                 Object.prototype.toString.call(trustedTypes), window.trustedTypes === trustedTypes].join('|'));
            """);

        page.Log.Should().Equal("null|TypeError|RangeError|TypeError|ok|ok|default|TypeError|TypeError|TypeError|[object TrustedTypePolicyFactory]|true");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-trustedtypepolicyfactory-getattributetype", "2.3.2 getAttributeType()")]
    public void Attribute_and_property_types_follow_the_sink_tables()
    {
        using var page = new SessionPage();
        page.Run("""
            var t = trustedTypes;
            log([t.getAttributeType('IFRAME', 'SRCDOC'), t.getAttributeType('script', 'src'), t.getAttributeType('div', 'onclick'),
                 t.getAttributeType('div', 'onnotanevent'), t.getAttributeType('script', 'href', 'http://www.w3.org/2000/svg'),
                 t.getAttributeType('script', 'href', 'http://www.w3.org/2000/svg', 'http://www.w3.org/1999/xlink'),
                 t.getAttributeType('script', 'src', null, 'urn:other'), t.getAttributeType('div', 'title'),
                 t.getPropertyType('script', 'textContent'), t.getPropertyType('DIV', 'innerHTML'), t.getPropertyType('div', 'innerhtml'),
                 t.getPropertyType('iframe', 'srcdoc'), t.getPropertyType('script', 'src', 'http://www.w3.org/2000/svg')].map(String).join('|'));
            """);

        page.Log.Should().Equal("TrustedHTML|TrustedScriptURL|TrustedScript|null|TrustedScriptURL|TrustedScriptURL|null|null|TrustedScript|TrustedHTML|null|TrustedHTML|null");
    }

    [SpecFact]
    [Spec(Spec, Base + "#integrations", "4 Integrations")]
    public void Sinks_accept_trusted_values()
    {
        using var page = new SessionPage();
        page.Run("""
            var policy = trustedTypes.createPolicy('sinks', { createHTML: function (s) { return s; }, createScriptURL: function (s) { return s; } });
            var div = document.createElement('div');
            div.innerHTML = policy.createHTML('<i>a</i>');
            div.insertAdjacentHTML('beforeend', policy.createHTML('<b>b</b>'));
            var script = document.createElement('script');
            script.setAttribute('src', policy.createScriptURL('https://a.test/s.js'));
            div.innerHTML = div.innerHTML;
            log([div.innerHTML, script.getAttribute('src')].join('|'));
            """);

        page.Log.Should().Equal("<i>a</i><b>b</b>|https://a.test/s.js");
    }

    [SpecFact]
    [Spec("ecma262", "https://tc39.es/ecma262/#sec-performeval", "19.2.1.1 PerformEval")]
    public void Eval_runs_the_code_of_a_TrustedScript()
    {
        using var page = new SessionPage();
        page.Run("""
            var policy = trustedTypes.createPolicy('s', { createScript: function (s) { return s; } });
            log('eval ' + String(eval(policy.createScript('1+1'))));
            log('empty ' + String(eval(trustedTypes.emptyScript)));
            log('indirect ' + (0, eval)(policy.createScript('2*3')));
            var plain = { toString: function () { return '9'; } };
            log('object ' + (eval(plain) === plain));
            """);

        page.Log.Should().Equal("eval 2", "empty undefined", "indirect 6", "object true");
    }

    [SpecFact]
    [Spec("trusted-types", "https://w3c.github.io/trusted-types/dist/spec/#get-trusted-type-compliant-string-algorithm", "4.1.3 Get Trusted Type compliant string")]
    public void Sinks_read_the_data_of_a_trusted_value_and_not_its_toString()
    {
        using var page = new SessionPage();
        page.Run("""
            var policy = trustedTypes.createPolicy('p', {
                createHTML: function (s) { return s; },
                createScript: function (s) { return s; },
                createScriptURL: function (s) { return s; }
            });
            var html = policy.createHTML('<b>real</b>');
            var script = policy.createScript('real script');
            TrustedHTML.prototype.toString = function () { return '<i>forged</i>'; };
            TrustedScript.prototype.toString = function () { return 'forged script'; };
            TrustedScriptURL.prototype.toString = function () { return 'forged url'; };

            var div = document.createElement('div');
            div.innerHTML = html;
            log('innerHTML ' + div.innerHTML);
            div.innerHTML = '';
            div.insertAdjacentHTML('beforeend', html);
            log('insertAdjacentHTML ' + div.innerHTML);
            var range = document.createRange();
            range.selectNodeContents(div);
            log('createContextualFragment ' + range.createContextualFragment(html).firstChild.outerHTML);
            log('DOMParser ' + new DOMParser().parseFromString(html, 'text/html').body.innerHTML);
            var frame = document.createElement('iframe');
            frame.srcdoc = html;
            log('srcdoc ' + frame.getAttribute('srcdoc'));
            div.setAttribute('data-x', script);
            log('setAttribute ' + div.getAttribute('data-x'));
            div.setAttributeNS(null, 'data-y', policy.createScriptURL('real url'));
            log('setAttributeNS ' + div.getAttribute('data-y'));
            var use = document.createElementNS('http://www.w3.org/2000/svg', 'use');
            use.href.baseVal = policy.createScriptURL('#real');
            log('SVG baseVal ' + use.href.baseVal);
            div.innerHTML = script;
            log('wrong type ' + div.innerHTML);
            """);

        page.Log.Should().Equal(
            "innerHTML <b>real</b>",
            "insertAdjacentHTML <b>real</b>",
            "createContextualFragment <b>real</b>",
            "DOMParser <b>real</b>",
            "srcdoc <b>real</b>",
            "setAttribute real script",
            "setAttributeNS real url",
            "SVG baseVal #real",
            "wrong type forged script");
    }
}
