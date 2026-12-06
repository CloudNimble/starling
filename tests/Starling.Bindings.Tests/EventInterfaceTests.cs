// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom.Events;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// Script-level behavior of the event interfaces: constructors, legacy initializers,
/// <c>document.createEvent</c>, pointer capture and the page lifecycle events.
/// </summary>
[TestClass]
public sealed class EventInterfaceTests
{
    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run("""
            globalThis.check = function (name, f) {
                try { log(name + '=' + f()); } catch (e) { log(name + '!' + e.name); }
            };
            """);
        page.Run(script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#js-dictionary", "3.2.17")]
    public void Constructors_read_inherited_dictionaries_first_and_members_in_lexicographic_order()
    {
        var log = Run("""
            var order = [];
            var init = new Proxy({}, { get(target, key) { if (typeof key === 'string') { order.push(key); } return undefined; } });
            new PointerEvent('x', init);
            log(order.join(','));
            """);

        log.Should().Equal(
            "bubbles,cancelable,composed,detail,view,which,altKey,ctrlKey,metaKey,modifierAltGraph,modifierCapsLock,"
            + "modifierFn,modifierFnLock,modifierHyper,modifierNumLock,modifierScrollLock,modifierSuper,modifierSymbol,"
            + "modifierSymbolLock,shiftKey,button,buttons,clientX,clientY,movementX,movementY,relatedTarget,screenX,screenY,altitudeAngle,"
            + "azimuthAngle,coalescedEvents,height,isPrimary,persistentDeviceId,pointerId,pointerType,predictedEvents,"
            + "pressure,tangentialPressure,tiltX,tiltY,twist,width");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#js-dictionary", "3.2.17")]
    [Spec("uievents", "https://w3c.github.io/uievents/#idl-mouseevent")]
    public void Constructors_convert_members_to_their_IDL_types()
    {
        var log = Run("""
            check('button', () => new MouseEvent('x', { button: 65537 }).button);
            check('buttons', () => new MouseEvent('x', { buttons: -1 }).buttons);
            check('nan', () => new MouseEvent('x', { clientX: NaN }));
            check('primitive', () => new MouseEvent('x', 5));
            check('nullinit', () => new MouseEvent('x', null).clientX);
            check('view', () => new UIEvent('x', { view: {} }));
            check('window', () => new UIEvent('x', { view: window }).view === window);
            check('related', () => new FocusEvent('x', { relatedTarget: 1 }));
            check('untrusted', () => new KeyboardEvent('keydown', { key: 'a' }).isTrusted);
            check('notype', () => new KeyboardEvent());
            check('undefinedtype', () => new UIEvent(undefined).type);
            check('data', () => new InputEvent('x', { data: null }).data);
            check('composing', () => new InputEvent('x', { isComposing: 1 }).isComposing);
            """);

        log.Should().Equal(
            "button=1", "buttons=65535", "nan!TypeError", "primitive!TypeError", "nullinit=0", "view!TypeError",
            "window=true", "related!TypeError", "untrusted=false", "notype!TypeError", "undefinedtype=undefined",
            "data=null", "composing=true");
    }

    [SpecFact]
    [Spec("uievents", "https://w3c.github.io/uievents/#dom-mouseevent-getmodifierstate")]
    public void GetModifierState_reports_the_init_modifiers_by_key_value()
    {
        var log = Run("""
            var m = new MouseEvent('x', { ctrlKey: true, modifierCapsLock: true });
            log([m.getModifierState('Control'), m.getModifierState('CapsLock'), m.getModifierState('Shift'),
                m.getModifierState('control'), m.ctrlKey].join(','));
            var k = new KeyboardEvent('x', { modifierAltGraph: true, shiftKey: true });
            log([k.getModifierState('AltGraph'), k.getModifierState('Shift'), k.shiftKey, k.altKey].join(','));
            """);

        log.Should().Equal("true,true,false,false,true", "true,true,true,false");
    }

    [SpecFact]
    [Spec("uievents", "https://w3c.github.io/uievents/#legacy-interface-MouseEvent")]
    public void Legacy_initializers_set_members_unless_the_event_is_dispatched()
    {
        var log = Run("""
            var m = document.createEvent('MouseEvents');
            m.initMouseEvent('click', true, true, window, 2, 10, 11, 12, 13, true, false, true, false, 1, document.body);
            log([m.type, m.bubbles, m.detail, m.view === window, m.screenX, m.clientY, m.ctrlKey, m.shiftKey, m.button,
                m.relatedTarget === document.body].join(','));
            var k = document.createEvent('KeyboardEvent');
            k.initKeyboardEvent('keydown', true, false, null, 'Enter', 3, false, true);
            log([k.type, k.key, k.location, k.altKey, k.view === null].join(','));
            var c = document.createEvent('CompositionEvent');
            c.initCompositionEvent('compositionend', false, false, null, 'abc');
            log(c.data);
            var u = new UIEvent('a');
            document.body.addEventListener('a', () => u.initUIEvent('b', true, true, null, 7));
            document.body.dispatchEvent(u);
            log(u.type + ':' + u.detail);
            check('noview', () => m.initMouseEvent('x', false, false, {}));
            """);

        log.Should().Equal("click,true,2,true,10,13,true,true,1,true", "keydown,Enter,3,true,true", "abc", "a:0",
            "noview!TypeError");
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#dom-document-createevent", "4.5")]
    public void CreateEvent_maps_the_legacy_names_and_rejects_others()
    {
        var log = Run("""
            for (const [name, iface] of [['HashChangeEvent', HashChangeEvent], ['beforeunloadevent', BeforeUnloadEvent],
                ['COMPOSITIONEVENT', CompositionEvent], ['UIEvents', UIEvent], ['MouseEvents', MouseEvent]]) {
                log(name + ':' + (Object.getPrototypeOf(document.createEvent(name)) === iface.prototype));
            }
            for (const name of ['TouchEvent', 'PopStateEvent', 'WheelEvent', 'KeyEvents', 'PointerEvent', 'ProgressEvent', 'UıEvent']) {
                check(name, () => document.createEvent(name));
            }
            check('dispatch', () => document.body.dispatchEvent(document.createEvent('HashChangeEvent')));
            """);

        log.Should().Equal("HashChangeEvent:true", "beforeunloadevent:true", "COMPOSITIONEVENT:true", "UIEvents:true",
            "MouseEvents:true", "TouchEvent!NotSupportedError", "PopStateEvent!NotSupportedError",
            "WheelEvent!NotSupportedError", "KeyEvents!NotSupportedError", "PointerEvent!NotSupportedError",
            "ProgressEvent!NotSupportedError", "UıEvent!NotSupportedError", "dispatch!InvalidStateError");
    }

    [SpecFact]
    [Spec("pointerlock", "https://w3c.github.io/pointerlock/#extensions-to-the-mouseevent-interface", "5")]
    public void Mouse_pointer_wheel_and_drag_events_read_movement_from_their_init_dictionary()
    {
        var log = Run("""
            var init = { movementX: 3, movementY: -2.5 };
            log([new MouseEvent('x').movementX, new MouseEvent('x', init).movementX, new MouseEvent('x', init).movementY,
                new PointerEvent('x', init).movementY, new WheelEvent('x', init).movementX, new DragEvent('x', init).movementY,
                'movementX' in document.createEvent('MouseEvent'), 'requestPointerLock' in Element.prototype,
                'onpointerlockchange' in document].join(','));
            """);

        log.Should().Equal("0,3,-2.5,-2.5,3,-2.5,true,false,false");
    }

    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#pointerevent-interface", "4.1")]
    public void PointerEvent_defaults_and_orientation_follow_the_init_dictionary()
    {
        var log = Run("""
            var p = new PointerEvent('pointerdown');
            log([p.pointerId, p.width, p.height, p.pressure, p.tiltX, p.tiltY, p.twist, p.altitudeAngle === Math.PI / 2,
                p.azimuthAngle, p.pointerType === '', p.isPrimary, p.persistentDeviceId, p instanceof MouseEvent].join(','));
            var t = new PointerEvent('x', { tiltX: 90, tiltY: 0 });
            log([t.altitudeAngle, t.azimuthAngle].join(','));
            var a = new PointerEvent('x', { altitudeAngle: 0, azimuthAngle: Math.PI / 2 });
            log([a.tiltX, a.tiltY].join(','));
            var f = new PointerEvent('x', { pressure: 0.3 });
            log(f.pressure === Math.fround(0.3));
            check('pressure', () => new PointerEvent('x', { pressure: 1e40 }));
            """);

        log.Should().Equal("0,1,1,0,0,0,0,true,0,true,false,0,true", "0,0", "0,90", "true", "pressure!TypeError");
    }

    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#dom-pointerevent-getcoalescedevents")]
    public void Constructed_events_return_the_coalesced_and_predicted_lists_they_were_given()
    {
        var log = Run("""
            var a = new PointerEvent('pointermove', { pointerId: 2 });
            var p = new PointerEvent('pointermove', { coalescedEvents: [a], predictedEvents: new Set([a, new PointerEvent('y')]) });
            var c = p.getCoalescedEvents();
            log([c.length, c[0] === a, c !== p.getCoalescedEvents(), p.getPredictedEvents().length,
                new PointerEvent('x').getCoalescedEvents().length].join(','));
            check('wrong', () => new PointerEvent('x', { coalescedEvents: [new MouseEvent('x')] }));
            check('notseq', () => new PointerEvent('x', { coalescedEvents: 1 }));
            """);

        log.Should().Equal("1,true,true,2,0", "wrong!TypeError", "notseq!TypeError");
    }

    [SpecFact]
    [Spec("pointerevents", "https://w3c.github.io/pointerevents/#setting-pointer-capture", "10.1")]
    public void Pointer_capture_rejects_inactive_pointers_and_needs_a_held_button()
    {
        var log = Run("""
            var el = document.body;
            check('set', () => { el.setPointerCapture(1); return el.hasPointerCapture(1); });
            check('missing', () => el.setPointerCapture(7));
            check('release', () => el.releasePointerCapture(7));
            check('has', () => el.hasPointerCapture(7));
            check('detached', () => document.createElement('div').setPointerCapture(1));
            """);

        log.Should().Equal("set=false", "missing!NotFoundError", "release!NotFoundError", "has=false",
            "detached!InvalidStateError");
    }

    [SpecFact]
    [Spec("touch-events", "https://w3c.github.io/touch-events/#touch-interface", "4")]
    public void Touch_constructor_requires_identifier_and_target()
    {
        var log = Run("""
            var t = new Touch({ identifier: 3, target: document.body, clientX: 5, force: 0.5, touchType: 'stylus' });
            log([t.identifier, t.target === document.body, t.clientX, t.force, t.touchType, t.radiusX].join(','));
            check('noid', () => new Touch({ target: document.body }));
            check('notarget', () => new Touch({ identifier: 1 }));
            check('type', () => new Touch({ identifier: 1, target: document.body, touchType: 'finger' }));
            var e = new TouchEvent('touchstart', { touches: [t], changedTouches: [t, t], ctrlKey: true });
            log([e.touches.length, e.touches[0] === t, e.touches.item(0) === t, e.touches.item(1), e.changedTouches.length,
                e.targetTouches.length, e.ctrlKey, e.getModifierState('Control'), e instanceof UIEvent].join(','));
            check('nottouch', () => new TouchEvent('x', { touches: [{}] }));
            """);

        log.Should().Equal("3,true,5,0.5,stylus,0", "noid!TypeError", "notarget!TypeError", "type!TypeError",
            "1,true,true,,2,0,true,true,true", "nottouch!TypeError");
    }

    // Touch Events §"Extensions to the GlobalEventHandlers mixin": a user agent whose
    // "expose legacy touch event APIs" is false must not implement the handlers.
    [SpecFact]
    [Spec("touch-events", "https://w3c.github.io/touch-events/#extensions-to-the-globaleventhandlers-mixin")]
    public void Legacy_touch_handlers_are_not_exposed_without_touch_input()
    {
        var log = Run("""
            log(['ontouchstart' in window, 'ontouchstart' in document, 'ontouchend' in document.body, typeof TouchEvent].join(','));
            """);

        log.Should().Equal("false,false,false,function");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/nav-history-apis.html#the-popstateevent-interface")]
    public void Html_event_constructors_keep_their_init_values()
    {
        var log = Run("""
            var state = { a: 1 };
            var p = new PopStateEvent('popstate', { state: state, hasUAVisualTransition: true });
            log([p.state === state, p.hasUAVisualTransition, new PopStateEvent('x').state, 'state' in new Event('x')].join(','));
            log(new PopStateEvent('x').state === null);
            var h = new HashChangeEvent('hashchange', { oldURL: 'a', newURL: 'b' });
            log(h.oldURL + h.newURL);
            log(new PageTransitionEvent('pageshow', { persisted: true }).persisted);
            var t = new ToggleEvent('toggle', { oldState: 'closed', newState: 'open', source: document.body });
            log([t.oldState, t.newState, t.source === document.body].join(','));
            var c = new CommandEvent('command', { command: 'show-modal' });
            log([c.command, c.source].join(','));
            log([new PageRevealEvent('x').viewTransition, new PageSwapEvent('x').activation].join(','));
            check('swap', () => new PageSwapEvent('x', { viewTransition: {} }));
            var pr = new ProgressEvent('progress', { lengthComputable: true, loaded: 3, total: 9 });
            log([pr.lengthComputable, pr.loaded, pr.total].join(','));
            var ap = new AnimationPlaybackEvent('finish', { currentTime: 5 });
            log([ap.currentTime, ap.timelineTime].join(','));
            log(new ContentVisibilityAutoStateChangeEvent('x', { skipped: true }).skipped);
            check('beforeunload', () => new BeforeUnloadEvent('x'));
            """);

        log.Should().Equal("true,true,,false", "true", "ab", "true", "closed,open,true", "show-modal,", ",", "swap!TypeError",
            "true,3,9", "5,", "true", "beforeunload!TypeError");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-platform-objects", "3.8")]
    public void Host_dispatched_events_reach_listeners_as_their_own_interface()
    {
        using var page = new SessionPage();
        page.Run("""
            for (const type of ['mql', 'close', 'pointer', 'progress', 'pagetransition', 'hashchange', 'popstate', 'beforeunload', 'plain']) {
                document.addEventListener(type, e => log(type + ':' + Object.getPrototypeOf(e).constructor.name));
            }
            """);
        Event[] events =
        [
            new Js.Hosting.MediaQueryListEvent("mql", default) { Media = "print", Matches = true },
            new CloseEvent("close") { Code = 1000 },
            new PointerEvent("pointer") { PointerType = "mouse" },
            new ProgressEvent("progress") { Loaded = 1 },
            new PageTransitionEvent("pagetransition"),
            new HashChangeEvent("hashchange"),
            new PopStateEvent("popstate"),
            new BeforeUnloadEvent("beforeunload"),
            new Event("plain"),
        ];

        foreach (var ev in events)
        {
            page.Session.DispatchEvent(page.Document, ev);
        }

        page.Log.Should().Equal(
            "mql:MediaQueryListEvent", "close:CloseEvent", "pointer:PointerEvent",
            "progress:ProgressEvent", "pagetransition:PageTransitionEvent", "hashchange:HashChangeEvent",
            "popstate:PopStateEvent", "beforeunload:BeforeUnloadEvent", "plain:Event");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/document-lifecycle.html#unload-a-document")]
    public void Load_and_unload_fire_pageshow_and_pagehide()
    {
        using var page = new SessionPage();
        page.Run("""
            for (const type of ['load', 'pageshow', 'beforeunload', 'pagehide', 'unload']) {
                window.addEventListener(type, e => log(type + ':' + e.constructor.name + ':' + e.isTrusted
                    + ':' + ('persisted' in e ? e.persisted : '-') + ':' + e.bubbles + ':' + e.cancelable));
            }
            window.onbeforeunload = () => 'leave?';
            window.addEventListener('beforeunload', e => log('returnValue:' + e.returnValue + ':' + e.defaultPrevented));
            """);

        page.Session.FireLoad();
        page.Session.FireBeforeUnload();
        page.Session.FireUnload();

        page.Log.Should().Equal(
            "load:Event:true:-:false:false",
            "pageshow:PageTransitionEvent:true:false:true:true",
            "beforeunload:BeforeUnloadEvent:true:-:false:true",
            "returnValue:leave?:true",
            "pagehide:PageTransitionEvent:true:false:true:true",
            "unload:Event:true:-:false:false");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/browsing-the-web.html#scroll-to-fragid")]
    public void Fragment_navigation_fires_a_HashChangeEvent_with_both_urls()
    {
        using var page = new SessionPage();
        page.Run("""
            window.addEventListener('hashchange', e => log([e instanceof HashChangeEvent, e.isTrusted, e.oldURL, e.newURL].join(',')));
            location.hash = 'next';
            log('sync');
            """);
        page.PumpUntilIdle();

        page.Log.Should().Equal("sync", $"true,true,{SessionPage.Url},{SessionPage.Url}#next");
    }
}
