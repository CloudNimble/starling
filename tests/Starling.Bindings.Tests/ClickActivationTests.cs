// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Activation behavior run by script-dispatched <c>click</c> events: <c>element.click()</c> and
/// <c>dispatchEvent(new MouseEvent('click'))</c>.
/// </summary>
[TestClass]
[Spec("dom", "https://dom.spec.whatwg.org/#concept-event-dispatch", "2.9")]
public sealed class ClickActivationTests
{
    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#checkbox-state-(type=checkbox)", "4.10.5.1.15")]
    public void Click_toggles_a_connected_checkbox_and_fires_input_then_change()
    {
        using var page = new SessionPage();

        page.Run("""
            var box = document.createElement('input');
            box.type = 'checkbox';
            document.body.appendChild(box);
            box.addEventListener('click', function () { log('click:' + box.checked); });
            box.addEventListener('input', function () { log('input:' + box.checked); });
            box.addEventListener('change', function () { log('change:' + box.checked); });
            box.click();
            log('after:' + box.checked);
            """);

        page.Log.Should().Equal("click:true", "input:true", "change:true", "after:true");
    }

    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#eventtarget-legacy-canceled-activation-behavior", "2.9")]
    public void Canceled_click_restores_checkedness_and_fires_no_change()
    {
        using var page = new SessionPage();

        page.Run("""
            var box = document.createElement('input');
            box.type = 'checkbox';
            document.body.appendChild(box);
            box.addEventListener('click', function (e) { log('click:' + box.checked); e.preventDefault(); });
            box.addEventListener('change', function () { log('change'); });
            box.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
            log('after:' + box.checked);
            """);

        page.Log.Should().Equal("click:true", "after:false");
    }

    [TestMethod]
    public void Click_event_that_is_not_a_MouseEvent_has_no_activation_behavior()
    {
        using var page = new SessionPage();

        page.Run("""
            var box = document.createElement('input');
            box.type = 'checkbox';
            document.body.appendChild(box);
            box.dispatchEvent(new Event('click', { bubbles: true }));
            log(box.checked);
            """);

        page.Log.Should().Equal("false");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#radio-button-state-(type=radio)", "4.10.5.1.16")]
    public void Radio_click_checks_it_and_cancel_restores_the_previous_group_member()
    {
        using var page = new SessionPage();

        page.Run("""
            var a = document.createElement('input'), b = document.createElement('input');
            a.type = b.type = 'radio';
            a.name = b.name = 'g';
            document.body.append(a, b);
            a.checked = true;
            b.click();
            log(a.checked + ',' + b.checked);
            a.addEventListener('click', function (e) { e.preventDefault(); });
            a.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
            log(a.checked + ',' + b.checked);
            """);

        page.Log.Should().Equal("false,true", "false,true");
    }

    [TestMethod]
    public void Clicking_an_already_checked_radio_fires_no_change()
    {
        using var page = new SessionPage();

        page.Run("""
            var radio = document.createElement('input');
            radio.type = 'radio';
            radio.checked = true;
            document.body.appendChild(radio);
            radio.addEventListener('change', function () { log('change'); });
            radio.click();
            log(radio.checked);
            """);

        page.Log.Should().Equal("true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#the-input-element", "4.10.5")]
    public void Dispatched_click_toggles_a_disabled_checkbox()
    {
        using var page = new SessionPage();

        page.Run("""
            var box = document.createElement('input');
            box.type = 'checkbox';
            box.disabled = true;
            document.body.appendChild(box);
            box.dispatchEvent(new MouseEvent('click'));
            log(box.checked);
            """);

        page.Log.Should().Equal("true");
    }

    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-event-dispatch", "2.9")]
    public void Non_bubbling_click_on_a_child_does_not_activate_its_parent()
    {
        using var page = new SessionPage();

        page.Run("""
            var box = document.createElement('input');
            box.type = 'checkbox';
            document.body.appendChild(box);
            var child = box.appendChild(document.createTextNode('x'));
            child.dispatchEvent(new MouseEvent('click'));
            log(box.checked);
            child.dispatchEvent(new MouseEvent('click', { bubbles: true }));
            log(box.checked);
            """);

        page.Log.Should().Equal("false", "true");
    }

    [TestMethod]
    [Spec("dom", "https://dom.spec.whatwg.org/#concept-event-dispatch", "2.9")]
    public void Activation_sees_a_finished_event_that_can_be_dispatched_again()
    {
        using var page = new SessionPage();

        page.Run("""
            var box = document.createElement('input');
            box.type = 'checkbox';
            document.body.appendChild(box);
            var other = document.createElement('div');
            var click = new MouseEvent('click');
            other.addEventListener('click', function (e) { log('redispatched:' + (e.target === other)); });
            box.addEventListener('change', function () {
                log([click.eventPhase, click.currentTarget, click.target === box, click.composedPath().length].join());
                other.dispatchEvent(click);
            });
            box.dispatchEvent(click);
            """);

        page.Log.Should().Equal("0,,true,0", "redispatched:true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#dom-click", "6.4.1")]
    public void Click_does_nothing_on_a_disabled_form_control()
    {
        using var page = new SessionPage();

        page.Run("""
            var box = document.createElement('input');
            box.type = 'checkbox';
            box.disabled = true;
            document.body.appendChild(box);
            box.addEventListener('click', function () { log('click'); });
            box.click();
            log(box.checked);
            """);

        page.Log.Should().Equal("false");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/dom.html#click-in-progress-flag", "6.4.1")]
    public void Click_inside_its_own_click_listener_does_not_recurse()
    {
        using var page = new SessionPage();

        page.Run("""
            var d = document.createElement('div');
            document.body.appendChild(d);
            d.addEventListener('click', function () { log('click'); d.click(); });
            d.click();
            """);

        page.Log.Should().Equal("click");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-elements.html#the-button-element", "4.10.6")]
    public void Submit_button_click_fires_submit_on_its_form()
    {
        using var page = new SessionPage();

        page.Run("""
            var form = document.createElement('form');
            var button = document.createElement('button');
            form.appendChild(button);
            document.body.appendChild(form);
            form.addEventListener('submit', function (e) { log('submit'); e.preventDefault(); });
            button.click();
            """);

        page.Log.Should().Equal("submit");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/input.html#submit-button-state-(type=submit)", "4.10.5.1.19")]
    public void Disabled_or_disconnected_submit_input_does_not_submit()
    {
        using var page = new SessionPage();

        page.Run("""
            var form = document.createElement('form');
            var input = document.createElement('input');
            input.type = 'submit';
            form.appendChild(input);
            form.addEventListener('submit', function (e) { log('submit'); e.preventDefault(); });
            input.click();
            document.body.appendChild(form);
            input.disabled = true;
            input.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
            log('enabled');
            input.disabled = false;
            input.click();
            """);

        page.Log.Should().Equal("enabled", "submit");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#form-submission-algorithm", "4.10.21.3")]
    public void Checkbox_inside_a_submit_button_activates_only_the_checkbox()
    {
        using var page = new SessionPage();

        page.Run("""
            var form = document.createElement('form');
            var button = document.createElement('button');
            var box = document.createElement('input');
            box.type = 'checkbox';
            button.appendChild(box);
            form.appendChild(button);
            document.body.appendChild(form);
            form.addEventListener('submit', function (e) { log('submit'); e.preventDefault(); });
            box.click();
            log(box.checked);
            """);

        page.Log.Should().Equal("true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/form-control-infrastructure.html#concept-form-reset", "4.10.21.5")]
    public void Reset_button_click_fires_reset_and_restores_text_values()
    {
        using var page = new SessionPage();

        page.Run("""
            var form = document.createElement('form');
            var text = document.createElement('input');
            text.setAttribute('value', 'initial');
            var reset = document.createElement('input');
            reset.type = 'reset';
            form.append(text, reset);
            document.body.appendChild(form);
            form.addEventListener('reset', function () { log('reset'); });
            text.value = 'typed';
            reset.click();
            log(text.value);
            """);

        page.Log.Should().Equal("reset", "initial");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/forms.html#the-label-element", "4.10.4")]
    public void Label_click_activates_its_labeled_control()
    {
        using var page = new SessionPage();

        page.Run("""
            var label = document.createElement('label');
            var box = document.createElement('input');
            box.type = 'checkbox';
            var span = document.createElement('span');
            label.append(box, span);
            document.body.appendChild(label);
            span.click();
            log(box.checked);
            """);

        page.Log.Should().Equal("true");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/interactive-elements.html#the-summary-element", "4.11.2")]
    public void Summary_click_toggles_its_parent_details()
    {
        using var page = new SessionPage();

        page.Run("""
            var details = document.createElement('details');
            var summary = document.createElement('summary');
            details.appendChild(summary);
            document.body.appendChild(details);
            summary.click();
            log(details.hasAttribute('open'));
            summary.click();
            log(details.hasAttribute('open'));
            """);

        page.Log.Should().Equal("true", "false");
    }

    [TestMethod]
    [Spec("html", "https://html.spec.whatwg.org/multipage/links.html#following-hyperlinks-2", "4.6.4")]
    public void Anchor_click_follows_a_same_document_fragment_link()
    {
        using var page = new SessionPage();

        page.Run("""
            window.addEventListener('hashchange', function () { log('hashchange:' + location.hash); });
            var a = document.createElement('a');
            a.setAttribute('href', '#target');
            document.body.appendChild(a);
            a.click();
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("hashchange:#target");
    }
}
