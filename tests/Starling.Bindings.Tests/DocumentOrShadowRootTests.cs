// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class DocumentOrShadowRootTests
{
    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run(script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-documentorshadowroot-activeelement", "6.6.4 activeElement")]
    public void ActiveElement_is_retargeted_to_the_tree_that_asks()
    {
        Run("""
            var outerHost = document.body.appendChild(document.createElement('div'));
            var outer = outerHost.attachShadow({ mode: 'open' });
            var innerHost = outer.appendChild(document.createElement('div'));
            var inner = innerHost.attachShadow({ mode: 'closed' });
            var input = inner.appendChild(document.createElement('input'));
            var other = document.body.appendChild(document.createElement('div')).attachShadow({ mode: 'open' });
            log(document.activeElement === document.body);
            log(outer.activeElement + ' ' + inner.activeElement);
            input.focus();
            log([document.activeElement === outerHost, outer.activeElement === innerHost, inner.activeElement === input, String(other.activeElement)].join());
            input.blur();
            log(document.activeElement === document.body);
            """).Should().Equal("true", "null null", "true,true,true,null", "true");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#focus-update-steps", "6.6.4")]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-focus", "6.6.5")]
    public void Script_focus_and_blur_fire_focus_events_and_skip_elements_that_cannot_take_focus()
    {
        Run("""
            var a = document.body.appendChild(document.createElement('button'));
            a.id = 'a';
            var b = document.body.appendChild(document.createElement('input'));
            b.id = 'b';
            var plain = document.body.appendChild(document.createElement('div'));
            var seen = [];
            function name(n) { return n ? (n.id || n.localName) : 'null'; }
            ['focus', 'blur', 'focusin', 'focusout'].forEach(function (type) {
              document.addEventListener(type, function (e) {
                seen.push(type + '@' + name(e.target) + '>' + name(e.relatedTarget) + ':' + name(document.activeElement) + ':' + e.isTrusted);
              }, true);
            });
            a.focus();
            b.focus();
            plain.focus();
            log(name(document.activeElement));
            b.blur();
            log(seen.join(' '));
            log(name(document.activeElement));
            """).Should().Equal(
            "b",
            "focus@a>null:a:true focusin@a>null:a:true blur@a>b:body:true focusout@a>b:body:true "
            + "focus@b>a:b:true focusin@b>a:b:true blur@b>null:body:true focusout@b>null:body:true",
            "body");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/infrastructure.html#dom-trees", "2.1.6")]
    public void Removing_the_focused_element_or_its_ancestor_moves_focus_to_the_body_without_blur()
    {
        Run("""
            var wrap = document.body.appendChild(document.createElement('div'));
            var input = wrap.appendChild(document.createElement('input'));
            var blurs = 0;
            input.addEventListener('blur', function () { blurs++; });
            input.focus();
            wrap.remove();
            log(document.activeElement === document.body);
            document.body.appendChild(wrap);
            log(document.activeElement === document.body);
            log(blurs);
            """).Should().Equal("true", "true", "0");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#dom-documentorshadowroot-activeelement", "6.6.4 activeElement")]
    public void ActiveElement_falls_back_to_the_document_element_without_a_body()
    {
        Run("""
            var doc = document.implementation.createDocument(null, 'root', null);
            log(doc.activeElement.localName);
            var html = document.implementation.createHTMLDocument('');
            html.body.remove();
            log(html.activeElement.localName);
            """).Should().Equal("root", "html");
    }

    [SpecFact]
    [Spec("cssom", "https://drafts.csswg.org/cssom/#dom-documentorshadowroot-stylesheets", "6.2.1 styleSheets")]
    public void Shadow_root_styleSheets_lists_the_sheets_of_its_own_tree()
    {
        Run("""
            var host = document.body.appendChild(document.createElement('div'));
            var root = host.attachShadow({ mode: 'open' });
            var sheets = root.styleSheets;
            log([sheets === root.styleSheets, sheets instanceof StyleSheetList, sheets.length].join());
            root.innerHTML = '<style>p { color: red }</style><div><style>b {}</style></div>';
            log(sheets.length + ' ' + sheets[0].cssRules[0].selectorText + ' ' + (sheets[1].ownerNode.parentNode.localName));
            log(document.styleSheets.length);
            """).Should().Equal("true,true,0", "2 p div", "0");
    }
}
