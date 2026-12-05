// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §8.5.2 <c>setHTMLUnsafe()</c>, <c>getHTML()</c> and
/// <c>Document.parseHTMLUnsafe()</c>, with declarative shadow roots.</summary>
[TestClass]
[Spec("html", "https://html.spec.whatwg.org/multipage/dynamic-markup-insertion.html#html-parsing-methods", "8.5.2")]
public sealed class UnsafeHtmlBindingTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    public void SetHTMLUnsafe_attaches_declarative_shadow_roots_that_innerHTML_leaves_as_templates()
    {
        Results("""
            var a = document.createElement('div');
            a.setHTMLUnsafe('<span id=host><template shadowrootmode=open shadowrootclonable shadowrootdelegatesfocus><b>in</b><slot></slot></template>light</span>');
            var host = a.firstChild;
            out(host.shadowRoot instanceof ShadowRoot);
            out(host.shadowRoot.innerHTML);
            out(host.shadowRoot.clonable + ',' + host.shadowRoot.delegatesFocus + ',' + host.shadowRoot.serializable + ',' + host.shadowRoot.mode);
            out(host.innerHTML);
            var b = document.createElement('div');
            b.innerHTML = '<span><template shadowrootmode=open><b>in</b></template></span>';
            out(b.firstChild.shadowRoot);
            out(b.firstChild.firstChild.localName);
            """).Should().Equal("true", "<b>in</b><slot></slot>", "true,true,false,open", "light", "null", "template");
    }

    [SpecFact]
    public void SetHTMLUnsafe_on_a_host_attaches_the_shadow_root_to_the_context_element()
    {
        Results("""
            var host = document.createElement('div');
            host.setHTMLUnsafe('<template shadowrootmode=closed><i>x</i></template><p>light</p>');
            out(host.shadowRoot);
            out(host.innerHTML);
            out(host.getHTML({ shadowRoots: [] }));
            """).Should().Equal("null", "<p>light</p>", "<p>light</p>");
    }

    [SpecFact]
    public void Second_declarative_shadow_root_for_one_host_stays_a_template()
    {
        Results("""
            var a = document.createElement('div');
            a.setHTMLUnsafe('<div><template shadowrootmode=open>1</template><template shadowrootmode=open>2</template></div>');
            out(a.firstChild.shadowRoot.innerHTML);
            out(a.firstChild.innerHTML);
            """).Should().Equal("1", "<template shadowrootmode=\"open\">2</template>");
    }

    [SpecFact]
    public void SetHTMLUnsafe_replaces_children_never_runs_scripts_and_fills_template_contents()
    {
        Results("""
            window.ran = 0;
            var a = document.createElement('div');
            a.appendChild(document.createElement('hr'));
            document.body.appendChild(a);
            a.setHTMLUnsafe('<p>1</p><script>window.ran++<\/script><img src=x onerror="window.ran++">');
            out(a.innerHTML);
            out(window.ran);
            var t = document.createElement('template');
            t.setHTMLUnsafe('<td>cell</td>');
            out(t.childNodes.length + ',' + t.content.firstChild.localName);
            var s = document.createElement('div').attachShadow({ mode: 'open' });
            s.setHTMLUnsafe('<tr><td>x</td></tr><span>y</span>');
            out(s.innerHTML);
            """).Should().Equal(
                "<p>1</p><script>window.ran++</script><img src=\"x\" onerror=\"window.ran++\">", "0",
                "0,td", "x<span>y</span>");
    }

    [SpecFact]
    public void GetHTML_serializes_only_the_selected_shadow_roots()
    {
        Results("""
            var outer = document.createElement('div');
            outer.innerHTML = '<span id=a></span><span id=b></span>';
            var a = outer.querySelector('#a').attachShadow({ mode: 'open', serializable: true });
            a.innerHTML = '<i>A</i>';
            var b = outer.querySelector('#b').attachShadow({ mode: 'closed', clonable: true, delegatesFocus: true });
            b.innerHTML = '<u>B</u>';
            out(outer.getHTML());
            out(outer.getHTML({ serializableShadowRoots: true }));
            out(outer.getHTML({ shadowRoots: [b] }));
            out(outer.getHTML({ serializableShadowRoots: true, shadowRoots: [b] }));
            out(a.getHTML());
            out(document.createElement('br').getHTML({ serializableShadowRoots: true }));
            out(Element.prototype.getHTML.length + ',' + ShadowRoot.prototype.getHTML.length + ',' + Element.prototype.setHTMLUnsafe.length);
            """).Should().Equal(
                "<span id=\"a\"></span><span id=\"b\"></span>",
                "<span id=\"a\"><template shadowrootmode=\"open\" shadowrootserializable=\"\"><i>A</i></template></span><span id=\"b\"></span>",
                "<span id=\"a\"></span><span id=\"b\"><template shadowrootmode=\"closed\" shadowrootdelegatesfocus=\"\" shadowrootclonable=\"\"><u>B</u></template></span>",
                "<span id=\"a\"><template shadowrootmode=\"open\" shadowrootserializable=\"\"><i>A</i></template></span><span id=\"b\"><template shadowrootmode=\"closed\" shadowrootdelegatesfocus=\"\" shadowrootclonable=\"\"><u>B</u></template></span>",
                "<i>A</i>",
                "",
                "0,0,1");
    }

    [SpecFact]
    public void GetHTML_output_round_trips_through_setHTMLUnsafe()
    {
        Results("""
            var src = document.createElement('div');
            src.setHTMLUnsafe('<p><template shadowrootmode=open shadowrootserializable><em>deep</em></template>t</p>');
            var copy = document.createElement('div');
            copy.setHTMLUnsafe(src.getHTML({ serializableShadowRoots: true }));
            out(copy.firstChild.shadowRoot.innerHTML);
            out(copy.getHTML({ serializableShadowRoots: true }) === src.getHTML({ serializableShadowRoots: true }));
            """).Should().Equal("<em>deep</em>", "true");
    }

    [SpecFact]
    public void GetHTML_rejects_bad_options()
    {
        Results("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var d = document.createElement('div');
            out(err(() => d.getHTML(5)));
            out(err(() => d.getHTML({ shadowRoots: 5 })));
            out(err(() => d.getHTML({ shadowRoots: [d] })));
            out(err(() => d.getHTML(null)));
            out(err(() => d.setHTMLUnsafe()));
            out(err(() => Element.prototype.getHTML.call(document)));
            """).Should().Equal("TypeError", "TypeError", "TypeError", "none", "TypeError", "TypeError");
    }

    [SpecFact]
    public void ParseHTMLUnsafe_returns_a_scriptless_html_document_with_shadow_roots()
    {
        Results("""
            window.ran = false;
            var doc = Document.parseHTMLUnsafe('<title>t</title><div id=h><template shadowrootmode=open><b>s</b></template></div><script>window.ran = true<\/script>');
            out(doc instanceof Document && !(doc instanceof XMLDocument));
            out(doc === document);
            out(doc.contentType);
            out(doc.URL);
            out(doc.title);
            out(doc.getElementById('h').shadowRoot.innerHTML);
            out(window.ran);
            out(Document.parseHTMLUnsafe.length);
            """).Should().Equal("true", "false", "text/html", "about:blank", "t", "<b>s</b>", "false", "1");
    }
}
