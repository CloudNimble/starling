// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The Fullscreen API where fullscreen is not supported.</summary>
[TestClass]
public sealed class FullscreenBindingTests
{
    [SpecFact]
    [Spec("fullscreen", "https://fullscreen.spec.whatwg.org/#dom-element-requestfullscreen", "3")]
    public void RequestFullscreen_rejects_and_fires_fullscreenerror_at_the_next_rendering_update()
    {
        using var page = new SessionPage();
        page.Run("""
            var el = document.body.appendChild(document.createElement('div'));
            document.addEventListener('fullscreenerror', function (e) {
              log('error:' + (e.target === el) + ':' + e.bubbles + ':' + e.composed + ':' + e.isTrusted);
            });
            document.onfullscreenerror = function () { log('handler'); };
            requestAnimationFrame(function () { log('raf'); });
            el.requestFullscreen().then(function () { log('resolved'); }, function (e) { log('rejected:' + e.name); });
            log('sync');
            """);
        page.PumpUntilLogged(5).GetAwaiter().GetResult();

        page.Log.Should().Equal("sync", "rejected:TypeError", "error:true:true:true:true", "handler", "raf");
        page.Errors.Should().BeEmpty();
    }

    [SpecFact]
    [Spec("fullscreen", "https://fullscreen.spec.whatwg.org/#run-the-fullscreen-steps", "2")]
    public void Fullscreenerror_targets_the_document_once_the_element_is_disconnected()
    {
        using var page = new SessionPage();
        page.Run("""
            var el = document.body.appendChild(document.createElement('div'));
            document.addEventListener('fullscreenerror', function (e) { log(e.target === document); });
            el.requestFullscreen().catch(function () {});
            el.remove();
            """);
        page.PumpUntilLogged(1).GetAwaiter().GetResult();

        page.Log.Should().Equal("true");
    }

    [SpecFact]
    [Spec("fullscreen", "https://fullscreen.spec.whatwg.org/#exit-fullscreen", "2")]
    public void Fullscreen_state_reads_as_never_fullscreen_and_exit_rejects()
    {
        using var page = new SessionPage();
        page.Run("""
            log(document.fullscreenEnabled + ',' + document.fullscreen + ',' + document.fullscreenElement);
            var root = document.body.appendChild(document.createElement('div')).attachShadow({ mode: 'open' });
            log(root.fullscreenElement);
            log('onfullscreenchange' in Element.prototype && 'onfullscreenerror' in Document.prototype);
            document.exitFullscreen().catch(function (e) { log('exit:' + e.name); });
            document.body.requestFullscreen({ navigationUI: 'bogus' }).catch(function (e) { log('options:' + e.name); });
            document.implementation.createHTMLDocument('').body.requestFullscreen().catch(function (e) { log('inactive:' + e.name); });
            """);
        page.PumpUntilLogged(6).GetAwaiter().GetResult();

        page.Log.Should().Equal("false,false,null", "null", "true", "exit:TypeError", "options:TypeError", "inactive:TypeError");
    }
}
