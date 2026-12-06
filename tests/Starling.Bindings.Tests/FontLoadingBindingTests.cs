// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Dom;
using Starling.Js.Bytecode;
using Starling.Js.Parse;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>
/// CSS Font Loading 3 on the Starling JS engine: <c>FontFace</c>,
/// <c>document.fonts</c> and <c>FontFaceSetLoadEvent</c>. Loads run against a
/// loopback server, a data URL or binary data holding the Open Sans font that
/// Starling.Paint bundles.
/// </summary>
[TestClass]
public sealed class FontLoadingBindingTests
{
    private const string Spec = "css-font-loading-3";
    private const string Draft = "https://drafts.csswg.org/css-font-loading/";

    private const string SampleFace =
        "@font-face { font-family: 'Test Sans'; src: url(test.woff2) format('woff2'); }";

    private static readonly byte[] FontBytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "OpenSans-Regular.ttf"));

    private static JsRuntime NewSession(string styleCss)
    {
        var doc = new Document();
        var html = doc.CreateElement("html");
        var head = doc.CreateElement("head");
        var style = doc.CreateElement("style");
        style.AppendChild(doc.CreateTextNode(styleCss));
        var body = doc.CreateElement("body");
        doc.AppendChild(html);
        html.AppendChild(head);
        head.AppendChild(style);
        html.AppendChild(body);
        var runtime = new JsRuntime();
        WindowBinding.Install(runtime, doc, Js.Hosting.WindowState.Create("about:blank"));
        return runtime;
    }

    private static JsValue Eval(JsRuntime runtime, string source)
    {
        var program = new JsParser(source).ParseProgram();
        var chunk = JsCompiler.Compile(program);
        new JsVm(runtime).Run(chunk);
        return runtime.GetGlobal("result");
    }

    private static string Text(JsRuntime runtime, string source) => Eval(runtime, source).AsString;

    private static Task<LocalServer> FontServer() => LocalServer.Start(async ctx =>
    {
        var (status, body) = ctx.Request.Url!.AbsolutePath switch
        {
            "/font.ttf" => (200, FontBytes),
            "/text.ttf" => (200, "not a font"u8.ToArray()),
            _ => (404, Array.Empty<byte>()),
        };
        ctx.Response.StatusCode = status;
        await ctx.Response.OutputStream.WriteAsync(body);
    });

    // --- document.fonts and CSS-connected faces ---

    [Spec(Spec, Draft + "#document-font-face-set", section: "5.2")]
    [SpecFact]
    public void DocumentFonts_holds_one_unloaded_css_connected_face_per_font_face_rule()
    {
        var rt = NewSession(SampleFace);

        Eval(rt, "result = document.fonts.size;").AsNumber.Should().Be(1);
        Text(rt, "result = [...document.fonts][0].family + '|' + document.styleSheets[0].cssRules[0].style.getPropertyValue('font-family');")
            .Should().Be("Test Sans|\"Test Sans\"", "the face reads its family from the rule, which serializes strings quoted");
        Text(rt, "result = [...document.fonts][0].status;").Should().Be("unloaded");
        Eval(rt, "result = document.fonts === document.fonts && document.fonts instanceof FontFaceSet && document.fonts instanceof EventTarget;")
            .AsBool.Should().BeTrue();
        Text(rt, "result = Object.prototype.toString.call(document.fonts);").Should().Be("[object FontFaceSet]");
        Text(rt, "result = document.fonts.status;").Should().Be("loaded");
    }

    [Spec(Spec, Draft + "#font-face-set-check", section: "3.5")]
    [SpecFact]
    public void Check_is_false_for_an_unloaded_matching_face_and_true_without_a_match()
    {
        var rt = NewSession(SampleFace);

        Eval(rt, "result = document.fonts.check('16px \"Test Sans\"');").AsBool.Should().BeFalse();
        Eval(rt, "result = document.fonts.check('16px Nonexistent');").AsBool.Should().BeTrue();
        Eval(rt, "result = document.fonts.check('16px \"Test Sans\"', '');").AsBool.Should().BeTrue("empty text removes every face");
    }

    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-operations", section: "3.7.6")]
    [SpecFact]
    public void FontFaceSet_check_requires_a_font_argument_and_valid_font_syntax()
    {
        var rt = NewSession(SampleFace);

        Text(rt, "try { document.fonts.check(); } catch (e) { result = e.name; }").Should().Be("TypeError");
        Text(rt, "try { document.fonts.check('inherit'); } catch (e) { result = e.name; }").Should().Be("SyntaxError");
        Text(rt, "try { document.fonts.check('Test Sans'); } catch (e) { result = e.name; }").Should().Be("SyntaxError");
        Text(rt, "try { new FontFaceSet(); } catch (e) { result = e.name; }").Should().Be("TypeError");
    }

    [Spec(Spec, Draft + "#document-font-face-set", section: "5.2")]
    [SpecFact]
    public void Css_connected_faces_cannot_be_added_deleted_or_cleared_and_come_first()
    {
        var rt = NewSession(SampleFace);
        Eval(rt, "var css = [...document.fonts][0]; var added = new FontFace('Added', 'url(a.ttf)'); document.fonts.add(added);");

        Eval(rt, "result = document.fonts.add(css) === document.fonts;").AsBool.Should().BeTrue("adding a face already in the set is a no-op");
        Eval(rt, "result = document.fonts.delete(css);").AsBool.Should().BeFalse();
        Eval(rt, "document.fonts.clear(); result = document.fonts.size === 1 && document.fonts.has(css) && !document.fonts.has(added);")
            .AsBool.Should().BeTrue();
        Eval(rt, "document.fonts.add(added); result = [...document.fonts].map(f => f.family).join('|');")
            .AsString.Should().Be("Test Sans|Added");
    }

    [Spec(Spec, Draft + "#dom-fontfaceset-add", section: "3")]
    [SpecFact]
    public void Adding_a_face_connected_to_another_document_throws_InvalidModificationError()
    {
        var rt = NewSession(SampleFace);

        Text(rt, """
            var iframeDoc = document.implementation.createHTMLDocument('');
            var style = iframeDoc.createElement('style');
            style.textContent = "@font-face { font-family: Other; src: url(o.ttf); }";
            iframeDoc.head.appendChild(style);
            var foreign = [...iframeDoc.fonts][0];
            try { document.fonts.add(foreign); result = 'added'; } catch (e) { result = e.name; }
            """).Should().Be("InvalidModificationError");
    }

    [Spec(Spec, Draft + "#font-face-css-connection", section: "2.3")]
    [SpecFact]
    public void Css_connected_face_and_its_rule_share_descriptors()
    {
        var rt = NewSession(SampleFace);
        Eval(rt, "var rule = document.styleSheets[0].cssRules[0]; var face = [...document.fonts][0];");

        Text(rt, "rule.style.setProperty('font-weight', 'bold'); result = face.weight;").Should().Be("bold");
        Text(rt, "face.style = 'italic'; result = rule.style.getPropertyValue('font-style');").Should().Be("italic");
        Text(rt, "face.unicodeRange = 'u+0-7f'; result = rule.style.getPropertyValue('unicode-range');").Should().Be("U+0-7F");
        Eval(rt, "result = face === [...document.fonts][0];").AsBool.Should().BeTrue();
    }

    [Spec(Spec, Draft + "#font-face-css-connection", section: "2.3")]
    [SpecFact]
    public void Family_names_that_are_not_identifiers_match_on_both_sides_of_the_connection()
    {
        var rt = NewSession("@font-face { font-family: \"Font Awesome 6 Free\"; src: url(a.ttf); }");
        Eval(rt, "var rule = document.styleSheets[0].cssRules[0]; var face = [...document.fonts][0];");

        Text(rt, "result = face.family;").Should().Be("Font Awesome 6 Free");
        Eval(rt, "result = document.fonts.check('16px \"Font Awesome 6 Free\"');").AsBool.Should().BeFalse("the unloaded face matches");
        Text(rt, "face.family = 'A 1'; result = face.family + '|' + rule.style.getPropertyValue('font-family') + '|' + document.fonts.check('16px \"A 1\"');")
            .Should().Be("A 1|\"A 1\"|false");
        Text(rt, "var own = new FontFace('Font Awesome 6 Free', 'url(b.ttf)'); result = own.status + '|' + own.family;")
            .Should().Be("unloaded|Font Awesome 6 Free");
    }

    [Spec(Spec, Draft + "#font-face-css-connection", section: "2.3")]
    [SpecFact]
    public void Changing_src_or_removing_the_rule_ends_the_connection()
    {
        var rt = NewSession(SampleFace);
        Eval(rt, "var sheet = document.styleSheets[0]; var first = [...document.fonts][0];");

        Eval(rt, "sheet.cssRules[0].style.setProperty('src', 'url(other.ttf)'); var second = [...document.fonts][0]; result = second !== first && document.fonts.size === 1;")
            .AsBool.Should().BeTrue();
        Eval(rt, "document.fonts.add(first); result = document.fonts.has(first) && document.fonts.delete(first);")
            .AsBool.Should().BeTrue("the old face is no longer CSS-connected");
        Eval(rt, "sheet.deleteRule(0); result = document.fonts.size === 0 && document.fonts.add(second) === document.fonts;")
            .AsBool.Should().BeTrue();
        Eval(rt, "sheet.insertRule(\"@font-face { font-family: New; src: url(n.ttf); }\", 0); result = [...document.fonts][0].family;")
            .AsString.Should().Be("New");
    }

    // --- FontFace descriptors ---

    [Spec(Spec, Draft + "#fontface-interface", section: "2")]
    [SpecFact]
    public void Descriptor_setters_store_the_serialized_value_and_throw_SyntaxError_on_bad_syntax()
    {
        var rt = NewSession("");
        Eval(rt, "var f = new FontFace('My Font', 'url(x.woff2)');");

        Text(rt, "f.style = 'oblique 10deg'; result = f.style;").Should().Be("oblique 10deg");
        Text(rt, "f.weight = '100   900'; result = f.weight;").Should().Be("100 900");
        Text(rt, "f.stretch = 'condensed'; result = f.stretch;").Should().Be("condensed");
        Text(rt, "f.unicodeRange = 'u+00-ff, U+4??'; result = f.unicodeRange;").Should().Be("U+0-FF, U+400-4FF");
        Text(rt, "f.featureSettings = '\"liga\" on, \"kern\" 0'; result = f.featureSettings;").Should().Be("\"liga\", \"kern\" 0");
        Text(rt, "f.variationSettings = '\"wght\" 650'; result = f.variationSettings;").Should().Be("\"wght\" 650");
        Text(rt, "f.display = 'SWAP'; result = f.display;").Should().Be("swap");
        Text(rt, "f.ascentOverride = '90%'; result = f.ascentOverride;").Should().Be("90%");

        foreach (var (attribute, value) in new[]
        {
            ("style", "sideways"), ("weight", "0"), ("weight", "bolder"), ("stretch", "-10%"),
            ("unicodeRange", "U+110000"), ("featureSettings", "\"lig\""), ("variationSettings", "\"wght\""),
            ("display", "fast"), ("ascentOverride", "-1%"),
        })
        {
            Text(rt, $"try {{ f.{attribute} = '{value.Replace("\"", "\\\"", StringComparison.Ordinal)}'; result = 'set'; }} catch (e) {{ result = e.name; }}")
                .Should().Be("SyntaxError", $"{attribute} = {value}");
        }

        Text(rt, "result = f.style + '|' + f.family;").Should().Be("oblique 10deg|My Font");
    }

    [Spec(Spec, Draft + "#font-face-constructor", section: "2.1")]
    [SpecFact]
    public void Constructor_applies_descriptor_defaults_and_starts_unloaded()
    {
        var rt = NewSession("");

        Text(rt, """
            var f = new FontFace('My Font', 'url(x.woff2)');
            result = [f.family, f.style, f.weight, f.stretch, f.unicodeRange, f.featureSettings, f.variationSettings,
                f.display, f.ascentOverride, f.descentOverride, f.lineGapOverride, f.status].join('|');
            """).Should().Be("My Font|normal|normal|normal|U+0-10FFFF|normal|normal|auto|normal|normal|normal|unloaded");
        Text(rt, "result = new FontFace('F', 'url(x)', { weight: 'bold', style: 'italic' }).weight;").Should().Be("bold");
    }

    // --- Loading ---

    [Spec(Spec, Draft + "#font-face-constructor", section: "2.1")]
    [SpecFact]
    public async Task Constructor_with_a_bad_descriptor_or_source_rejects_loaded_with_SyntaxError()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run("""
            var bad = new FontFace('F', 'url(x)', { weight: 'heavy' });
            log(bad.status + ':' + bad.family + ':' + bad.weight + ':' + (bad.loaded === bad.loaded) + ':' + (bad.load() === bad.loaded));
            bad.loaded.catch(e => log(e.name));
            new FontFace('F', 'http://example.com/naked.woff').loaded.catch(e => log('naked ' + e.name));
            """);

        await page.PumpUntilLogged(3);

        page.Log.Should().Equal("error:::true:true", "SyntaxError", "naked SyntaxError");
    }

    [Spec(Spec, Draft + "#font-face-load", section: "2.2")]
    [SpecFact]
    public async Task Load_fetches_the_font_and_moves_the_set_through_loading_and_loaded()
    {
        await using var server = await FontServer();
        using var page = new LoopbackPage(server.BaseUrl + "/page.html");
        page.Run("""
            var face = new FontFace('Served', 'url(missing.ttf), url(font.ttf)');
            var firstReady = document.fonts.ready;
            document.fonts.onloading = e => log('loading:' + e.fontfaces.length + ':' + (e instanceof FontFaceSetLoadEvent));
            document.fonts.addEventListener('loadingdone', e => log('done:' + (e.fontfaces[0] === face) + ':' + Object.isFrozen(e.fontfaces)));
            document.fonts.add(face);
            var promise = face.load();
            log(face.status + ':' + document.fonts.status + ':' + (document.fonts.ready !== firstReady) + ':' + (promise === face.loaded));
            document.fonts.ready.then(set => log('ready:' + (set === document.fonts) + ':' + face.status));
            promise.then(f => log('loaded:' + (f === face) + ':' + document.fonts.check('16px Served')));
            """);

        await page.PumpUntilLogged(5);

        page.Log.Should().BeEquivalentTo(
            ["loading:loading:true:true", "loading:0:true", "loaded:true:true", "ready:true:loaded", "done:true:true"],
            options => options.WithoutStrictOrdering());
        page.Log[0].Should().Be("loading:loading:true:true");
    }

    [Spec(Spec, Draft + "#font-face-load", section: "2.2")]
    [SpecFact]
    public async Task Load_rejects_with_NetworkError_when_no_source_yields_a_font()
    {
        await using var server = await FontServer();
        using var page = new LoopbackPage(server.BaseUrl + "/page.html");
        page.Run("""
            var missing = new FontFace('Missing', 'url(none.ttf)');
            var text = new FontFace('Text', 'url(text.ttf)');
            document.fonts.add(missing);
            document.fonts.addEventListener('loadingerror', e => log('error-event:' + e.fontfaces.length));
            missing.load().catch(e => log('missing:' + e.name + ':' + missing.status));
            text.load().catch(e => log('text:' + e.name));
            """);

        await page.PumpUntilLogged(3);

        page.Log.Should().BeEquivalentTo(["missing:NetworkError:error", "text:NetworkError", "error-event:1"]);
    }

    [Spec(Spec, Draft + "#font-face-constructor", section: "2.1")]
    [SpecFact]
    public async Task Binary_data_loads_in_tasks_and_bad_data_rejects_with_SyntaxError()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run($$"""
            var bytes = Uint8Array.from(atob('{{Convert.ToBase64String(FontBytes)}}'), c => c.charCodeAt(0));
            var good = new FontFace('Bin', bytes.buffer);
            var bad = new FontFace('Junk', new Uint8Array([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]));
            log(good.status);
            good.loaded.then(f => log('good:' + f.status));
            bad.loaded.catch(e => log('bad:' + e.name + ':' + bad.status));
            """);

        await page.PumpUntilLogged(3);

        page.Log.Should().Equal("unloaded", "good:loaded", "bad:SyntaxError:error");
    }

    [Spec(Spec, Draft + "#font-face-load", section: "2.2")]
    [SpecFact]
    public async Task Data_url_source_loads()
    {
        using var page = new LoopbackPage("http://127.0.0.1:1/");
        page.Run($$"""
            var face = new FontFace('Inline', 'url(data:font/ttf;base64,{{Convert.ToBase64String(FontBytes)}}) format("truetype")');
            face.load().then(f => log(f.status));
            """);

        await page.PumpUntilLogged(1);

        page.Log.Should().Equal("loaded");
    }

    [Spec(Spec, Draft + "#font-face-load", section: "2.2")]
    [SpecFact]
    public async Task Blob_url_source_of_the_page_origin_loads_until_revoked()
    {
        await using var server = await FontServer();
        using var page = new LoopbackPage(server.BaseUrl + "/page.html");
        page.Run($$"""
            var bytes = Uint8Array.from(atob('{{Convert.ToBase64String(FontBytes)}}'), c => c.charCodeAt(0));
            var url = URL.createObjectURL(new Blob([bytes], { type: 'font/ttf' }));
            new FontFace('Blob', 'url(' + url + ')').load().then(f => {
                log('blob:' + f.status);
                URL.revokeObjectURL(url);
                var revoked = new FontFace('Revoked', 'url(' + url + ')');
                revoked.load().catch(e => log('revoked:' + e.name));
            });
            """);

        await page.PumpUntilLogged(2);

        page.Log.Should().Equal("blob:loaded", "revoked:NetworkError");
    }

    [Spec(Spec, Draft + "#font-face-set-load", section: "3.4")]
    [SpecFact]
    public async Task FontFaceSet_load_loads_the_matching_faces_by_style_and_unicode_range()
    {
        await using var server = await FontServer();
        using var page = new LoopbackPage(server.BaseUrl + "/page.html");
        page.Run("""
            var regular = new FontFace('Fam', 'url(font.ttf)');
            var bold = new FontFace('Fam', 'url(font.ttf)', { weight: 'bold' });
            var latin = new FontFace('Ranged', 'url(font.ttf)', { unicodeRange: 'U+0-7F' });
            [regular, bold, latin].forEach(f => document.fonts.add(f));
            log(document.fonts.check('bold 16px Fam'));
            document.fonts.load('bold 16px Fam').then(list => log('bold:' + list.length + ':' + (list[0] === bold) + ':' + regular.status + ':' + document.fonts.check('bold 16px Fam')));
            document.fonts.load('16px Ranged', '一').then(list => log('cjk:' + list.length + ':' + latin.status));
            document.fonts.load('16px/2 Nope, Ranged').then(list => log('latin:' + list.length));
            document.fonts.load('bogus').catch(e => log('bogus:' + e.name));
            """);

        await page.PumpUntilLogged(5);

        page.Log.Should().BeEquivalentTo(["false", "bold:1:true:unloaded:true", "cjk:0:unloaded", "latin:1", "bogus:SyntaxError"]);
    }

    [Spec(Spec, Draft + "#font-face-set-check", section: "3.5")]
    [SpecFact]
    public void Check_ignores_faces_whose_unicode_range_misses_the_text()
    {
        var rt = NewSession("");
        Eval(rt, "document.fonts.add(new FontFace('R', 'url(r.ttf)', { unicodeRange: 'U+0-7F' }));");

        Eval(rt, "result = document.fonts.check('16px R', 'abc');").AsBool.Should().BeFalse();
        Eval(rt, "result = document.fonts.check('16px R', '\\u4e00');").AsBool.Should().BeTrue();
    }

    // --- Events and setlike ---

    [Spec(Spec, Draft + "#fontfacesetloadevent", section: "3")]
    [SpecFact]
    public void FontFaceSetLoadEvent_constructor_keeps_the_same_frozen_fontfaces_array()
    {
        var rt = NewSession("");

        Eval(rt, """
            var f = new FontFace('E', 'url(e)');
            var e = new FontFaceSetLoadEvent('loadingdone', { fontfaces: [f], bubbles: true });
            result = e.type === 'loadingdone' && e.bubbles && e.fontfaces === e.fontfaces && e.fontfaces[0] === f
                && Object.isFrozen(e.fontfaces) && new FontFaceSetLoadEvent('x').fontfaces.length === 0 && e instanceof Event;
            """).AsBool.Should().BeTrue();
        Text(rt, "try { new FontFaceSetLoadEvent('x', { fontfaces: [1] }); } catch (err) { result = err.name; }").Should().Be("TypeError");
        Text(rt, "try { FontFaceSetLoadEvent('x'); } catch (err) { result = err.name; }").Should().Be("TypeError");
    }

    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-setlike", section: "3.7.11")]
    [SpecFact]
    public void FontFaceSet_is_setlike_over_its_entries()
    {
        var rt = NewSession(SampleFace);
        Eval(rt, "var a = new FontFace('A', 'url(a)'); document.fonts.add(a);");

        Eval(rt, """
            var seen = [];
            document.fonts.forEach(function (value, key, set) { seen.push(value === key && set === document.fonts && this.marker); }, { marker: 1 });
            var entries = [...document.fonts.entries()];
            result = seen.join() === '1,1' && entries.length === 2 && entries[1][0] === a && entries[1][1] === a
                && [...document.fonts.keys()][1] === a && [...document.fonts.values()][1] === a
                && FontFaceSet.prototype[Symbol.iterator] === FontFaceSet.prototype.values
                && FontFaceSet.prototype.keys === FontFaceSet.prototype.values && FontFaceSet.prototype.values.name === 'values'
                && FontFaceSet.prototype.values.length === 0 && FontFaceSet.prototype.forEach.length === 1
                && Object.prototype.toString.call(document.fonts.values()) === '[object Set Iterator]';
            """).AsBool.Should().BeTrue();
        Text(rt, "try { document.fonts.has({}); } catch (e) { result = e.name; }").Should().Be("TypeError");
        Text(rt, "try { FontFaceSet.prototype.values.call({}); } catch (e) { result = e.name; }").Should().Be("TypeError");
    }

    [Spec("webidl", "https://webidl.spec.whatwg.org/#es-creating-platform-objects", section: "3.9")]
    [SpecFact]
    public void Realms_sharing_a_document_share_faces_but_not_script_wrappers()
    {
        var doc = new Document();
        var first = new JsRuntime();
        var second = new JsRuntime();
        WindowBinding.Install(first, doc, Js.Hosting.WindowState.Create("about:blank"));
        WindowBinding.Install(second, doc, Js.Hosting.WindowState.Create("about:blank"));
        Eval(first, "var f = new FontFace('Test', 'url(a)'); f.marker = 1; document.fonts.add(f);");

        Eval(second, "document.fonts.forEach(f => { f.weight = 'bold'; result = f.marker; });").IsUndefined.Should().BeTrue();
        Text(first, "result = f.weight;").Should().Be("bold");
    }

    // --- Hostile input ---

    [Spec(Spec, Draft + "#find-the-matching-font-faces", section: "3.3")]
    [SpecFact]
    public void Deeply_nested_font_and_descriptor_values_are_syntax_errors()
    {
        var rt = NewSession("");
        Eval(rt, "var f = new FontFace('N', 'url(n)'); var deep = '('.repeat(200000);");

        Text(rt, "try { document.fonts.check('16px ' + deep); } catch (e) { result = e.name; }").Should().Be("SyntaxError");
        Text(rt, "try { f.style = 'oblique ' + deep; } catch (e) { result = e.name; }").Should().Be("SyntaxError");
        Text(rt, "result = new FontFace('N', 'url(n)' + deep).status;").Should().Be("error");
        Text(rt, "try { f.unicodeRange = 'U+' + '?'.repeat(200000); } catch (e) { result = e.name; }").Should().Be("SyntaxError");
    }
}
