// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.Events;
using Starling.Spec;

namespace Starling.Dom.Tests;

[TestClass]
public sealed class DesignModeFocusTests
{
    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interaction.html#making-entire-documents-editable:-the-designmode-idl-attribute", "6.8.2")]
    public void Turning_design_mode_on_blurs_the_focused_element_through_the_focus_update_steps()
    {
        var doc = new Document();
        var html = (Element)doc.AppendChild(doc.CreateElement("html"));
        var body = (Element)html.AppendChild(doc.CreateElement("body"));
        var input = (Element)body.AppendChild(doc.CreateElement("input"));
        HtmlFocus.FocusFromScript(input, default);
        var log = new List<string>();
        input.AddEventListener("blur", _ => log.Add("blur"));
        input.AddEventListener("focusout", e => log.Add("focusout:" + (((FocusEvent)e).RelatedTarget is null)));

        doc.DesignMode = "on";

        log.Should().Equal("blur", "focusout:True");
        doc.FocusedElement.Should().BeNull();
    }
}
