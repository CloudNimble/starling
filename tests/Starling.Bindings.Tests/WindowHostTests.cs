// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Dom.Events;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>The Window global and its host objects as Web IDL interfaces: Window,
/// Navigator, Location, Screen, BarProp, VisualViewport and MediaQueryList.</summary>
[TestClass]
public sealed class WindowHostTests
{
    private const string Html = "https://html.spec.whatwg.org/multipage/";
    private const string CssomView = "https://drafts.csswg.org/cssom-view/";
    private const string ChromeUserAgent = "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";

    // ---- Window ---------------------------------------------------------------

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#named-properties-object", "3.7.4")]
    public void Window_is_an_interface_whose_prototype_inherits_from_the_named_properties_object()
    {
        var env = new Env();
        env.Eval("""
            var named = Object.getPrototypeOf(Window.prototype);
            result = [
              window instanceof Window, window instanceof EventTarget,
              Object.prototype.toString.call(window),
              Object.getPrototypeOf(window) === Window.prototype,
              Object.prototype.toString.call(named),
              Object.getPrototypeOf(named) === EventTarget.prototype,
              typeof WindowProperties,
              Object.getPrototypeOf(Window) === EventTarget,
              Window.prototype.constructor === Window,
            ].join();
            """).AsString.Should().Be("true,true,[object Window],true,[object WindowProperties],true,undefined,true,true");
    }

    [SpecFact]
    [Spec("webidl", "https://webidl.spec.whatwg.org/#interface-object", "3.7.1")]
    public void Window_cannot_be_constructed_or_called()
    {
        var env = new Env();
        env.Eval("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            result = [err(() => new Window()), err(() => Window())].join();
            """).AsString.Should().Be("TypeError,TypeError");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#dom-window-closed", "window.close")]
    public void Close_closes_a_window_whose_history_has_one_entry()
    {
        var env = new Env("https://example.com/");
        env.Eval("result = [closed, close(), closed].join();").AsString.Should().Be("false,,true");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#script-closable", "script-closable")]
    public void Close_leaves_a_window_with_more_history_open()
    {
        var env = new Env("https://example.com/");
        env.Eval("history.pushState(null, '', '/next'); close(); result = closed;").AsBool.Should().BeFalse();
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#browser-interface-elements", "BarProp")]
    public void Each_bar_is_a_distinct_visible_BarProp()
    {
        var env = new Env();
        env.Eval("""
            var bars = [locationbar, menubar, personalbar, scrollbars, statusbar, toolbar];
            result = [
              bars.every(b => b instanceof BarProp && b.visible === true),
              new Set(bars).size, locationbar === locationbar,
            ].join();
            """).AsString.Should().Be("true,6,true");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#the-window-object", "Window")]
    public void Window_status_stores_a_string_and_the_fixed_state_members_report_no_isolation()
    {
        var env = new Env();
        env.Eval("""
            var before = status;
            status = 42;
            result = [JSON.stringify(before), typeof status, status, originAgentCluster, crossOriginIsolated,
              blur(), captureEvents(), releaseEvents()].join();
            """).AsString.Should().Be("\"\",string,42,false,false,,,");
    }

    [SpecFact]
    [Spec("html", Html + "timers-and-user-prompts.html#cannot-show-simple-dialogs", "cannot show simple dialogs")]
    public void Simple_dialogs_return_the_answers_for_a_user_agent_that_cannot_show_them()
    {
        var env = new Env();
        env.Eval("""
            result = [alert('a') === undefined, alert() === undefined, confirm('b'), prompt('c', 'd'), print() === undefined].join();
            """).AsString.Should().Be("true,true,false,,true");
        env.Eval("result = prompt() === null;").AsBool.Should().BeTrue();
    }

    [SpecFact]
    [Spec("html", Html + "obsolete.html#dom-external-addsearchprovider", "External")]
    public void External_is_a_same_object_External_whose_methods_do_nothing()
    {
        var env = new Env();
        env.Eval("""
            result = [external instanceof External, external === external,
              external.AddSearchProvider(), external.IsSearchProviderInstalled()].join();
            """).AsString.Should().Be("true,true,,");
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#dom-window-moveto", "browsing context")]
    public void Window_geometry_matches_the_viewport_and_move_or_resize_does_nothing()
    {
        var env = new Env(options: new WindowInstallOptions(InnerWidth: 640, InnerHeight: 480));
        env.Eval("""
            moveTo(10, 20); moveBy(1, 1); resizeTo(100, 100); resizeBy(5, 5);
            result = [screenX, screenY, screenLeft, screenTop, outerWidth, outerHeight].join();
            """).AsString.Should().Be("0,0,0,0,640,480");
        env.Eval("screenX = 7; result = screenX;").AsNumber.Should().Be(7);
    }

    // ---- Navigator ------------------------------------------------------------

    [SpecFact]
    [Spec("html", Html + "system-state.html#the-navigator-object", "Navigator")]
    public void Navigator_is_an_interface_with_the_NavigatorID_constants()
    {
        var env = new Env();
        env.Eval("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var userAgent = Object.getOwnPropertyDescriptor(Navigator.prototype, 'userAgent').get;
            result = [
              navigator instanceof Navigator, clientInformation === navigator,
              navigator.appCodeName, navigator.appName, navigator.product, navigator.vendorSub === '',
              err(() => new Navigator()), err(() => userAgent.call({})),
              Object.prototype.hasOwnProperty.call(navigator, 'userAgent'),
            ].join();
            """).AsString.Should().Be("true,true,Mozilla,Netscape,Gecko,true,TypeError,TypeError,false");
    }

    [SpecFact]
    [Spec("html", Html + "system-state.html#concept-navigator-compatibility-mode", "navigator compatibility mode")]
    public void Gecko_compatibility_mode_exposes_oscpu_and_taintEnabled()
    {
        var env = new Env(options: new WindowInstallOptions(UserAgent: "Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0"));
        env.Eval("result = [navigator.productSub, navigator.taintEnabled(), JSON.stringify(navigator.oscpu)].join();")
            .AsString.Should().Be("20100101,false,\"Linux x86_64\"");
    }

    [SpecFact]
    [Spec("html", Html + "system-state.html#concept-navigator-compatibility-mode", "navigator compatibility mode")]
    public void Chrome_compatibility_mode_hides_the_Gecko_members()
    {
        var env = new Env(options: new WindowInstallOptions(UserAgent: ChromeUserAgent));
        env.Eval("result = [navigator.productSub, 'taintEnabled' in navigator, 'oscpu' in navigator].join();")
            .AsString.Should().Be("20030107,false,false");
    }

    [SpecFact]
    [Spec("html", Html + "system-state.html#pdf-viewing-support", "PDF viewing support")]
    public void Plugin_lists_are_empty_without_a_PDF_viewer()
    {
        var env = new Env();
        env.Eval("""
            var p = navigator.plugins, m = navigator.mimeTypes;
            result = [
              navigator.pdfViewerEnabled, p instanceof PluginArray, m instanceof MimeTypeArray,
              p === navigator.plugins, p.length, m.length, p.item(0), p.namedItem('PDF Viewer'),
              m.namedItem('application/pdf'), p[0], p.refresh(), typeof Plugin, typeof MimeType,
            ].join();
            """).AsString.Should().Be("false,true,true,true,0,0,,,,,,function,function");
    }

    [SpecFact]
    [Spec("html", Html + "interaction.html#user-activation-data-model", "user activation")]
    public void A_keydown_gives_sticky_and_transient_activation_until_the_duration_passes()
    {
        double now = 1000;
        var env = new Env(options: new WindowInstallOptions(MonotonicTimeMs: () => now));
        string State() => env.Eval("result = [navigator.userActivation.hasBeenActive, navigator.userActivation.isActive].join();").AsString;

        env.Eval("result = navigator.userActivation instanceof UserActivation && navigator.userActivation === navigator.userActivation;")
            .AsBool.Should().BeTrue();
        State().Should().Be("false,false");

        WindowBinding.NotifyUserActivation(env.Runtime, new KeyboardEvent("keydown") { Key = "Escape" });
        State().Should().Be("false,false");

        WindowBinding.NotifyUserActivation(env.Runtime, new KeyboardEvent("keydown") { Key = "a" });
        State().Should().Be("true,true");

        now += 5000;
        State().Should().Be("true,false");
    }

    // ---- Location -------------------------------------------------------------

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#the-location-interface", "Location")]
    public void Location_members_are_unforgeable_own_properties()
    {
        var env = new Env("https://example.com/a?b#c");
        env.Eval("""
            var href = Object.getOwnPropertyDescriptor(location, 'href');
            var assign = Object.getOwnPropertyDescriptor(location, 'assign');
            var valueOf = Object.getOwnPropertyDescriptor(location, 'valueOf');
            result = [
              location instanceof Location, location === window.location,
              href.configurable, href.enumerable, typeof href.set,
              assign.configurable, assign.writable,
              'href' in Location.prototype,
              valueOf.value === Object.prototype.valueOf, valueOf.configurable,
              location[Symbol.toPrimitive], delete location.href, String(location), location + '',
            ].join();
            """).AsString.Should().Be(
            "true,true,false,true,function,false,false,false,true,false,,false,https://example.com/a?b#c,https://example.com/a?b#c");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#the-location-interface", "Location")]
    public void Location_getters_read_the_parts_of_the_document_url()
    {
        var env = new Env("https://user@example.com:8080/a/b?q=1#frag");
        env.Eval("""
            result = [location.protocol, location.host, location.hostname, location.port,
              location.pathname, location.search, location.hash, location.origin].join(' ');
            """).AsString.Should().Be("https: example.com:8080 example.com 8080 /a/b ?q=1 #frag https://example.com:8080");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#dom-location-hash", "location.hash")]
    public void Hash_setter_navigates_within_the_document()
    {
        var env = new Env("https://example.com/page");
        env.Eval("""
            var events = 0;
            addEventListener('hashchange', () => events++);
            location.hash = 'one';
            var first = location.href;
            location.hash = '#one';
            result = [first, location.href, events, history.length].join(' ');
            """).AsString.Should().Be("https://example.com/page#one https://example.com/page#one 0 2");
        env.Eval("result = events;").AsNumber.Should().Be(1);
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#dom-location-replace", "location.replace")]
    public void Assign_adds_and_replace_reuses_a_history_entry()
    {
        var env = new Env("https://example.com/page");
        env.Eval("""
            location.assign('#a');
            var afterAssign = history.length;
            location.replace('#b');
            result = [afterAssign, history.length, location.hash].join();
            """).AsString.Should().Be("2,2,#b");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#dom-location-protocol", "location.protocol")]
    public void Invalid_url_input_throws_a_SyntaxError()
    {
        var env = new Env("https://example.com/page");
        env.Eval("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name + ':' + (e instanceof DOMException); } }
            result = [err(() => { location.protocol = '1bad'; }), err(() => location.assign('http://[')),
              err(() => { location.href = 'http://['; }), location.href].join();
            """).AsString.Should().Be("SyntaxError:true,SyntaxError:true,SyntaxError:true,https://example.com/page");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#dom-location-search", "location.search")]
    public void Url_part_setters_that_leave_the_document_go_through_the_cross_document_path()
    {
        var env = new Env("https://example.com/page");
        var warnings = new List<string>();
        env.Runtime.Realm.ConsoleSink = (level, message) => warnings.Add(message);
        env.Eval("""
            location.search = 'q=1';
            location.port = '8080';
            location.pathname = '/other';
            result = location.href;
            """).AsString.Should().Be("https://example.com/page");
        warnings.Should().Equal(
            "Navigation to https://example.com/page?q=1 ignored: cross-document navigation is not wired.",
            "Navigation to https://example.com:8080/page ignored: cross-document navigation is not wired.",
            "Navigation to https://example.com/other ignored: cross-document navigation is not wired.");
    }

    [SpecFact]
    [Spec("html", Html + "nav-history-apis.html#dom-location-ancestororigins", "location.ancestorOrigins")]
    public void Ancestor_origins_of_a_top_level_document_is_an_empty_DOMStringList()
    {
        var env = new Env("https://example.com/");
        env.Eval("""
            var list = location.ancestorOrigins;
            result = [list instanceof DOMStringList, list.length, list.item(0), list.contains('https://example.com'),
              list === location.ancestorOrigins].join();
            """).AsString.Should().Be("true,0,,false,true");
    }

    // ---- Screen and VisualViewport --------------------------------------------

    [SpecFact]
    [Spec("cssom-view", CssomView + "#the-screen-interface", "Screen")]
    public void Screen_is_a_same_object_Screen_sized_like_the_viewport()
    {
        var env = new Env(options: new WindowInstallOptions(InnerWidth: 640, InnerHeight: 480));
        env.Eval("""
            result = [screen instanceof Screen, screen === screen, screen.width, screen.height,
              screen.availWidth, screen.availHeight, screen.colorDepth, screen.pixelDepth, screen.orientation.type].join();
            """).AsString.Should().Be("true,true,640,480,640,480,24,24,landscape-primary");
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#the-visualviewport-interface", "VisualViewport")]
    public void Visual_viewport_is_the_unscaled_layout_viewport()
    {
        var env = new Env(options: new WindowInstallOptions(InnerWidth: 640, InnerHeight: 480));
        env.Eval("""
            var v = visualViewport;
            result = [v instanceof VisualViewport, v instanceof EventTarget, v === visualViewport,
              v.width, v.height, v.scale, v.offsetLeft, v.offsetTop, v.pageLeft, v.pageTop].join();
            """).AsString.Should().Be("true,true,true,640,480,1,0,0,0,0");
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#run-the-resize-steps", "resize steps")]
    public void Visual_viewport_fires_resize_when_the_viewport_size_changes()
    {
        var env = new Env(options: new WindowInstallOptions(InnerWidth: 640, InnerHeight: 480));
        env.Eval("""
            var log = [];
            visualViewport.addEventListener('resize', e => log.push(e.type + ':' + e.isTrusted + ':' + visualViewport.width));
            visualViewport.onresize = () => log.push('handler');
            """);
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 640, 480));
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 800, 600));
        env.Eval("result = log.join();").AsString.Should().Be("resize:true:800,handler");
    }

    // ---- MediaQueryList -------------------------------------------------------

    [SpecFact]
    [Spec("cssom-view", CssomView + "#the-mediaquerylist-interface", "MediaQueryList")]
    public void MatchMedia_returns_a_new_MediaQueryList_each_call()
    {
        var host = new MediaHost { Width = 600 };
        var env = new Env(options: new WindowInstallOptions(LayoutHost: host));
        env.Eval("""
            var a = matchMedia('(min-width: 500px)');
            result = [a instanceof MediaQueryList, a instanceof EventTarget, a.media, a.matches,
              a === matchMedia('(min-width: 500px)'), matchMedia('print').matches, a.onchange].join();
            """).AsString.Should().Be("true,true,(min-width: 500px),true,false,false,");
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#evaluate-media-queries-and-report-changes", "report changes")]
    public void A_viewport_change_that_flips_the_result_fires_change_at_every_listener_kind()
    {
        var host = new MediaHost { Width = 600 };
        var env = new Env(options: new WindowInstallOptions(LayoutHost: host));
        env.Eval("""
            var log = [];
            var mql = matchMedia('(min-width: 500px)');
            mql.addEventListener('change', e => log.push('event:' + (e instanceof MediaQueryListEvent && e.isTrusted) + ':' + e.matches + ':' + e.media));
            function legacy(e) { log.push('legacy:' + e.matches); }
            mql.addListener(legacy);
            mql.onchange = e => log.push('handler:' + e.matches);
            """);

        host.Width = 400;
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 400, 300));
        env.Eval("result = [mql.matches, log.join()].join(' ');").AsString
            .Should().Be("false event:true:false:(min-width: 500px),legacy:false,handler:false");

        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 450, 300));
        env.Eval("mql.removeListener(legacy); result = log.length;").AsNumber.Should().Be(3);

        host.Width = 700;
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 700, 300));
        env.Eval("result = log.slice(3).join();").AsString.Should().Be("event:true:true:(min-width: 500px),handler:true");
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#evaluate-media-queries-and-report-changes", "report changes")]
    public void Lists_that_script_has_dropped_are_not_evaluated_again()
    {
        var host = new MediaHost { Width = 600 };
        var env = new Env(options: new WindowInstallOptions(LayoutHost: host));
        env.Eval("for (var i = 0; i < 100000; i++) { matchMedia('(min-width: 500px)').matches; } result = 0;");
        CollectGarbage();

        host.Evaluations = 0;
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 400, 300));

        host.Evaluations.Should().BeLessThan(100);
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#evaluate-media-queries-and-report-changes", "report changes")]
    public void A_list_with_a_change_listener_reports_after_script_drops_it()
    {
        var host = new MediaHost { Width = 600 };
        var env = new Env(options: new WindowInstallOptions(LayoutHost: host));
        env.Eval("""
            var log = [];
            (function () { matchMedia('(min-width: 500px)').addEventListener('change', e => log.push('a:' + e.matches)); })();
            (function () { matchMedia('(min-width: 500px)').onchange = e => log.push('b:' + e.matches); })();
            """);
        CollectGarbage();

        host.Width = 400;
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 400, 300));

        env.Eval("result = log.join();").AsString.Should().Be("a:false,b:false");
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#evaluate-media-queries-and-report-changes", "report changes")]
    public void A_listener_added_after_a_flip_fires_only_on_the_next_flip()
    {
        var host = new MediaHost { Width = 600 };
        var env = new Env(options: new WindowInstallOptions(LayoutHost: host));
        env.Eval("var log = []; var mql = matchMedia('(min-width: 500px)');");

        host.Width = 400;
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 400, 300));
        env.Eval("mql.addEventListener('change', e => log.push(e.matches));");
        host.Width = 300;
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 300, 300));
        host.Width = 700;
        env.Runtime.WithActiveVm(() => WindowBinding.ViewportResized(env.Runtime, 700, 300));

        env.Eval("result = log.join();").AsString.Should().Be("true");
    }

    [SpecFact]
    [Spec("html", Html + "interaction.html#activation-triggering-input-event", "activation triggering input event")]
    public void Script_dispatched_input_events_do_not_activate_the_window()
    {
        var env = new Env("https://example.com/");
        env.Eval("""
            document.body.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
            document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'a', bubbles: true }));
            document.body.click();
            result = [navigator.userActivation.hasBeenActive, navigator.userActivation.isActive].join();
            """).AsString.Should().Be("false,false");
    }

    private static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#dom-mediaquerylist-addlistener", "addListener")]
    public void AddListener_ignores_null_and_rejects_a_non_object()
    {
        var env = new Env();
        env.Eval("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var mql = matchMedia('screen');
            result = [err(() => mql.addListener(null)), err(() => mql.removeListener(undefined)), err(() => mql.addListener(5))].join();
            """).AsString.Should().Be("none,none,TypeError");
    }

    [SpecFact]
    [Spec("cssom-view", CssomView + "#the-mediaquerylist-interface", "MediaQueryListEvent")]
    public void MediaQueryListEvent_reads_its_init_dictionary()
    {
        var env = new Env();
        env.Eval("""
            function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }
            var e = new MediaQueryListEvent('change', { media: '(color)', matches: true, bubbles: true });
            var d = new MediaQueryListEvent('x');
            result = [e instanceof Event, e.type, e.media, e.matches, e.bubbles, JSON.stringify(d.media), d.matches,
              err(() => new MediaQueryListEvent()), err(() => MediaQueryListEvent('change'))].join();
            """).AsString.Should().Be("true,change,(color),true,true,\"\",false,TypeError,TypeError");
    }

    private sealed class Env
    {
        public Env(string url = "about:blank", WindowInstallOptions options = default)
        {
            var doc = new Document();
            var html = doc.CreateElement("html");
            doc.AppendChild(html);
            html.AppendChild(doc.CreateElement("body"));
            Runtime = new JsRuntime();
            WindowBinding.Install(Runtime, doc, Js.Hosting.WindowState.Create(url), options);
        }

        public JsRuntime Runtime { get; }

        public JsValue Eval(string source)
        {
            var chunk = JsCompiler.Compile(new JsParser(source).ParseProgram());
            new JsVm(Runtime).Run(chunk);
            return Runtime.GetGlobal("result");
        }
    }

    private sealed class MediaHost : ILayoutHost
    {
        public GeometryVersion GeometryVersion => default;

        public double Width { get; set; }

        public bool TryGetBoundingClientRect(Element element, out ViewportRect rect)
        {
            rect = default;
            return false;
        }

        public bool TryGetOffsetMetrics(Element element, out OffsetMetrics metrics)
        {
            metrics = default;
            return false;
        }

        public string GetComputedProperty(Element element, string propertyName) => string.Empty;

        public int Evaluations { get; set; }

        public bool MatchMedia(string query)
        {
            Evaluations++;
            return query == "(min-width: 500px)" && Width >= 500;
        }
    }
}
