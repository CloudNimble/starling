// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>HTML §4.10.3 named and indexed properties of the form element.</summary>
[TestClass]
public sealed class FormNamedPropertiesTests
{
    private const string FormNamedItem = "https://html.spec.whatwg.org/multipage/forms.html#dom-form-nameditem";
    private const string FormSection = "4.10.3 The form element";

    private static SessionPage PageWith(string bodyHtml)
    {
        var page = new SessionPage();
        page.Run("document.body.innerHTML = " + System.Text.Json.JsonSerializer.Serialize(bodyHtml) + ";");
        return page;
    }

    [SpecFact]
    [Spec("html", FormNamedItem, FormSection)]
    public void The_past_names_map_keeps_a_renamed_control_until_it_leaves_the_form()
    {
        using var page = PageWith("<form id=f><input name=a></form>");

        page.Run("""
            var f = document.getElementById('f');
            var input = f.a;
            input.name = 'b';
            var seen = [f.a === input, f.b === input, Object.getOwnPropertyNames(f).indexOf('a') >= 0];
            document.body.appendChild(input);
            seen.push(typeof f.a, typeof f.b);
            log(seen.join());
            """);

        page.Log.Should().Equal("true,true,true,undefined,undefined");
    }

    [SpecFact]
    [Spec("html", FormNamedItem, FormSection)]
    public void A_name_never_resolved_through_the_getter_is_not_remembered()
    {
        using var page = PageWith("<form id=f><input name=a></form>");

        page.Run("""
            var f = document.getElementById('f');
            f.elements[0].name = 'b';
            log([typeof f.a, f.b.localName].join());
            """);

        page.Log.Should().Equal("undefined,input");
    }

    [SpecFact]
    [Spec("html", FormNamedItem, FormSection)]
    public void Img_elements_answer_only_when_no_control_matches()
    {
        using var page = PageWith("<form id=f><img name=pic><img id=pic><img name=solo><input name=both><img name=both></form>");

        page.Run("""
            var f = document.getElementById('f');
            log([Object.prototype.toString.call(f.pic), f.pic.length, f.solo.localName, f.both.localName, f.length].join());
            """);

        page.Log.Should().Equal("[object RadioNodeList],2,img,input,1");
    }

    [SpecFact]
    [Spec("html", FormNamedItem, FormSection)]
    public void A_control_name_shadows_a_form_member()
    {
        using var page = PageWith("<form id=f action=/go><input name=action><input name=submit></form>");

        page.Run("""
            var f = document.getElementById('f');
            log([f.action.localName, f.submit.localName, f[0] === f.action, f[1] === f.submit, typeof f[2]].join());
            """);

        page.Log.Should().Equal("input,input,true,true,undefined");
    }
}
