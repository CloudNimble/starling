// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML "DOM tree accessors": the named properties of Document.</summary>
[TestClass]
public sealed class DocumentNamedPropertiesTests
{
    private const string NamedItem = "https://html.spec.whatwg.org/multipage/dom.html#dom-document-nameditem";
    private const string NamedItemSection = "3.1.5 DOM tree accessors";

    private static SessionPage PageWith(string bodyHtml)
    {
        var page = new SessionPage();
        page.Run("document.body.innerHTML = " + System.Text.Json.JsonSerializer.Serialize(bodyHtml) + ";");
        return page;
    }

    [SpecFact]
    [Spec("html", NamedItem, NamedItemSection)]
    public void An_object_inside_another_object_is_not_exposed()
    {
        using var page = PageWith(
            "<object name=outer><object name=inner id=innerId></object><embed name=innerEmbed></object>"
            + "<object id=outerId></object><embed name=topEmbed>");

        page.Run("""
            log(['outer', 'inner', 'innerId', 'innerEmbed', 'outerId', 'topEmbed'].map(function (n) { return typeof document[n]; }).join());
            """);

        page.Log.Should().Equal("object,undefined,undefined,undefined,object,object");
    }

    [SpecFact]
    [Spec("html", NamedItem, NamedItemSection)]
    public void An_img_id_names_the_document_only_when_the_img_has_a_name()
    {
        using var page = PageWith("<img id=withName name=n><img id=noName><div id=plainDiv></div><form name=f></form>");

        page.Run("""
            log([typeof document.withName, typeof document.n, typeof document.noName, typeof document.plainDiv, document.f.localName].join());
            """);

        page.Log.Should().Equal("object,object,undefined,undefined,form");
    }

    [SpecFact]
    [Spec("html", NamedItem, NamedItemSection)]
    public void A_document_named_property_follows_the_tree()
    {
        using var page = PageWith("<form name=f></form>");

        page.Run("""
            var form = document.f;
            var seen = [form.localName];
            form.remove();
            seen.push(typeof document.f);
            document.body.appendChild(form);
            form.setAttribute('name', 'g');
            seen.push(typeof document.f, document.g === form);
            var second = document.createElement('img');
            second.name = 'g';
            document.body.appendChild(second);
            seen.push(document.g.length, typeof document.missing, 'missing' in document);
            log(seen.join());
            """);

        page.Log.Should().Equal("form,undefined,undefined,true,2,undefined,false");
    }
}
