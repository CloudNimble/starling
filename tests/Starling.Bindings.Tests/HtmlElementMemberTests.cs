// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class HtmlElementMemberTests
{
    private const string Html = "https://html.spec.whatwg.org/multipage/";

    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run("""
            function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }
            function has(proto, name) { return Object.prototype.hasOwnProperty.call(proto, name); }
            """ + script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-domtokenlist-supports", "7.1 DOMTokenList")]
    public void Token_list_supports_reads_the_attribute_supported_tokens()
    {
        Run("""
            var link = document.createElement('link');
            var a = document.createElement('a');
            log([link.relList.supports('stylesheet'), link.relList.supports('PreLoad'), link.relList.supports('modulepreload'),
                link.relList.supports('bogus'), a.relList.supports('noopener'), document.createElement('form').relList.supports('x'),
                document.createElement('iframe').sandbox.supports('allow-scripts'), link.blocking.supports('render')].join());
            log([code(function () { document.body.classList.supports('a'); }), code(function () { link.sizes.supports('any'); }),
                code(function () { document.createElement('output').htmlFor.supports('x'); })].join());
            """).Should().Equal("true,true,true,false,false,false,false,true", "TypeError,TypeError,TypeError");
    }

    [SpecFact]
    [Spec("html", Html + "input.html#dom-input-colorspace", "4.10.5 The input element")]
    [Spec("html", Html + "interaction.html#dom-accesskeylabel", "6.7.2 The accessKey attribute")]
    public void Input_color_space_is_limited_to_known_values_and_access_key_label_names_the_key()
    {
        Run("""
            var input = document.createElement('input');
            log(input.colorSpace);
            input.setAttribute('colorspace', 'DISPLAY-P3');
            log(input.colorSpace);
            input.colorSpace = 'bogus';
            log(input.getAttribute('colorspace') + ' ' + input.colorSpace);
            var b = document.createElement('button');
            log(JSON.stringify(b.accessKeyLabel) + ' ' + has(HTMLElement.prototype, 'accessKeyLabel'));
            b.accessKey = 'k';
            log(b.accessKeyLabel);
            b.accessKey = 'ab ! 7';
            log(b.accessKeyLabel);
            """).Should().Equal("limited-srgb", "display-p3", "bogus limited-srgb", "\"\" true", "Alt+Shift+K", "Alt+Shift+7");
    }

    [SpecFact]
    [Spec("html", Html + "scripting.html#dom-script-async", "4.12.1 The script element")]
    public void Script_async_follows_the_force_async_flag()
    {
        Run("""
            var made = document.createElement('script');
            var parsed = document.createElement('div');
            parsed.innerHTML = '<script></script><script async></script>';
            log([made.async, made.hasAttribute('async'), parsed.firstChild.async, parsed.lastChild.async].join());
            made.async = false;
            log(made.async + ' ' + made.hasAttribute('async'));
            var added = document.createElement('script');
            added.setAttribute('async', '');
            added.removeAttribute('async');
            var set = document.createElement('script');
            set.async = true;
            set.removeAttribute('async');
            log([added.async, set.async, made.cloneNode().async].join());
            """).Should().Equal("true,false,false,true", "false false", "false,false,true");
    }

    [SpecFact]
    [Spec("html", Html + "scripting.html#dom-template-content", "4.12.3 The template element")]
    public void Template_content_and_script_async_live_on_their_own_prototypes()
    {
        Run("""
            var div = document.createElement('div');
            log(['content' in div, 'async' in div, has(HTMLTemplateElement.prototype, 'content'), has(HTMLScriptElement.prototype, 'async')].join());
            log(document.createElement('template').content instanceof DocumentFragment);
            log(code(function () { Object.getOwnPropertyDescriptor(HTMLTemplateElement.prototype, 'content').get.call(div); }));
            """).Should().Equal("false,false,true,true", "true", "TypeError");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-domimplementation", "4.5.1 DOMImplementation")]
    public void DOMImplementation_members_are_on_its_prototype()
    {
        Run("""
            var impl = document.implementation;
            log([impl === document.implementation, impl instanceof DOMImplementation, Object.getOwnPropertyNames(impl).length,
                 has(DOMImplementation.prototype, 'createHTMLDocument'), Object.prototype.toString.call(impl)].join());
            log(code(function () { new DOMImplementation(); }) + ' ' + code(function () { DOMImplementation.prototype.hasFeature.call({}); }));
            log(impl.createHTMLDocument('x').title + ' ' + impl.createDocumentType('html', '', '').name + ' ' + impl.hasFeature());
            """).Should().Equal("true,true,0,true,[object DOMImplementation]", "TypeError TypeError", "x html true");
    }

    [SpecFact]
    [Spec("html", Html + "scripting.html#dom-script-text", "4.12.1 The script element")]
    public void Script_and_title_text_use_child_text_and_anchor_text_uses_descendant_text()
    {
        Run("""
            var s = document.createElement('script');
            s.appendChild(document.createTextNode('a'));
            s.appendChild(document.createElement('b')).textContent = 'skip';
            s.appendChild(document.createTextNode('c'));
            log(s.text);
            s.text = 'x';
            log(s.childNodes.length + s.text);
            var t = document.createElement('title');
            t.textContent = 'one';
            t.appendChild(document.createElement('i')).textContent = 'two';
            log(t.text);
            var a = document.createElement('a');
            a.innerHTML = 'one<i>two</i>';
            log(a.text);
            a.text = 'z';
            log(a.innerHTML);
            """).Should().Equal("ac", "1x", "one", "onetwo", "z");
    }

    [SpecFact]
    [Spec("html", Html + "scripting.html#dom-script-supports", "4.12.1 supports()")]
    public void Script_supports_matches_known_types_exactly()
    {
        Run("""
            log(['classic', 'module', 'importmap', 'speculationrules', 'Module', 'text/javascript', ''].map(HTMLScriptElement.supports).join());
            log(code(function () { HTMLScriptElement.supports(); }) + ' ' + ('supports' in HTMLScriptElement.prototype));
            """).Should().Equal("true,true,true,true,false,false,false", "TypeError false");
    }

    [SpecFact]
    [Spec("html", Html + "image-maps.html#dom-map-areas", "4.8.13 The map element")]
    public void Map_areas_is_a_live_collection_of_descendant_areas()
    {
        Run("""
            var m = document.createElement('map');
            m.innerHTML = '<area id=a><div><area id=b></div><a id=c></a>';
            var areas = m.areas;
            log(areas.length + ' ' + areas[1].id + ' ' + (areas instanceof HTMLCollection));
            m.appendChild(document.createElement('area'));
            log(areas.length);
            """).Should().Equal("2 b true", "3");
    }

    [SpecFact]
    [Spec("html", Html + "urls-and-fetching.html#fetch-priority-attributes", "2.5.7 Fetch priority attributes")]
    public void Enumerated_script_link_and_template_attributes_are_limited_to_known_values()
    {
        Run("""
            var s = document.createElement('script');
            log(s.fetchPriority + ' ' + JSON.stringify(s.referrerPolicy));
            s.setAttribute('fetchpriority', 'HIGH');
            s.setAttribute('referrerpolicy', 'bogus');
            log(s.fetchPriority + ' ' + JSON.stringify(s.referrerPolicy));
            var l = document.createElement('link');
            l.fetchPriority = 'nope';
            log(l.getAttribute('fetchpriority') + ' ' + l.fetchPriority);
            var t = document.createElement('template');
            log(JSON.stringify(t.shadowRootMode) + ' ' + t.shadowRootSlotAssignment);
            t.setAttribute('shadowrootmode', 'Closed');
            t.setAttribute('shadowrootslotassignment', 'MANUAL');
            log(t.shadowRootMode + ' ' + t.shadowRootSlotAssignment);
            t.shadowRootMode = 'x';
            log(t.getAttribute('shadowrootmode') + ' ' + JSON.stringify(t.shadowRootMode));
            """).Should().Equal("auto \"\"", "high \"\"", "nope auto", "\"\" named", "closed manual", "x \"\"");
    }
}
