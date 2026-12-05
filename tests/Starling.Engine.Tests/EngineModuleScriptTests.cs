using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Engine.Tests;

/// <summary>
/// Engine-level coverage for <c>&lt;script type="module"&gt;</c>: inline modules,
/// external module entry points, and a multi-file import graph including
/// a cyclic-import case. Modules run deferred (after parse) and may mutate the
/// DOM, so results surface in <see cref="RenderOutcome.DisplayText"/>.
/// </summary>
[TestClass]
public sealed class EngineModuleScriptTests
{
    private static readonly RenderOptions DefaultOptions = new(new ViewportSize(800, 600), 16f);

    private const string ImportMapsUrl = "https://html.spec.whatwg.org/multipage/webappapis.html#import-maps";
    private const string ImportMapsSection = "8.1.5.2 Import maps";

    [TestMethod]
    public async Task Inline_module_with_relative_import_mutates_dom()
    {
        await using var fixture = new ModuleFixture();
        fixture.WriteFile("lib.js", "export const message = 'from-module';");
        var html = @"<!doctype html><html><body>
            <p id='out'>placeholder</p>
            <script type='module'>
                import { message } from './lib.js';
                document.getElementById('out').textContent = message;
            </script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("from-module");
        outcome.DisplayText.Should().NotContain("placeholder");
    }

    [TestMethod]
    public async Task External_module_entry_resolves_named_imports()
    {
        await using var fixture = new ModuleFixture();
        fixture.WriteFile("math.js", "export function add(a, b){ return a + b; } export const base = 10;");
        fixture.WriteFile("entry.js", @"
            import { add, base } from './math.js';
            document.getElementById('out').textContent = 'sum=' + add(base, 5);
        ");
        var html = @"<!doctype html><html><body>
            <p id='out'>placeholder</p>
            <script type='module' src='./entry.js'></script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("sum=15");
    }

    [TestMethod]
    public async Task Module_graph_with_cycle_resolves()
    {
        await using var fixture = new ModuleFixture();
        // a <-> b cyclic import; function declarations cross the cycle.
        fixture.WriteFile("a.js", @"
            import { labelB } from './b.js';
            export function labelA(){ return 'A'; }
            globalThis.__cycleResult = labelB();
        ");
        fixture.WriteFile("b.js", @"
            import { labelA } from './a.js';
            export function labelB(){ return 'B+' + labelA(); }
        ");
        var html = @"<!doctype html><html><body>
            <p id='out'>placeholder</p>
            <script type='module'>
                import './a.js';
                document.getElementById('out').textContent = globalThis.__cycleResult;
            </script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("B+A");
    }

    [TestMethod]
    public async Task Live_binding_across_module_boundary_is_observed()
    {
        await using var fixture = new ModuleFixture();
        fixture.WriteFile("counter.js",
            "export let count = 0; export function inc(){ count = count + 1; }");
        var html = @"<!doctype html><html><body>
            <p id='out'>placeholder</p>
            <script type='module'>
                import { count, inc } from './counter.js';
                inc(); inc(); inc();
                document.getElementById('out').textContent = 'count=' + count;
            </script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("count=3");
    }

    [SpecFact]
    [Spec("html", ImportMapsUrl, ImportMapsSection)]
    public async Task Import_map_resolves_bare_specifiers_for_inline_and_external_modules()
    {
        await using var fixture = new ModuleFixture();
        fixture.WriteFile("react-fa5e2e82.js", "export const name = 'react-fa5e2e82';");
        fixture.WriteFile("react-dom-client-35b30812.js", "export const name = 'client-35b30812';");
        fixture.WriteFile("entry.js", @"
            import { name } from 'react-dom/client';
            document.getElementById('external').textContent = name;
        ");
        var html = @"<!doctype html><html><head>
            <script type='importmap'>{""imports"":{
                ""react"":""./react-fa5e2e82.js"",
                ""react-dom/client"":""./react-dom-client-35b30812.js""}}</script>
        </head><body>
            <p id='inline'>placeholder</p>
            <p id='external'>placeholder</p>
            <script type='module'>
                import { name } from 'react';
                document.getElementById('inline').textContent = name;
            </script>
            <script type='module' src='./entry.js'></script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("react-fa5e2e82");
        outcome.DisplayText.Should().Contain("client-35b30812");
        outcome.DisplayText.Should().NotContain("placeholder");
    }

    [SpecFact]
    [Spec("html", ImportMapsUrl, ImportMapsSection)]
    public async Task Import_map_applies_to_dynamic_import_from_a_classic_script()
    {
        await using var fixture = new ModuleFixture();
        fixture.WriteFile("lib-1a2b3c.js", "export const message = 'dynamic-through-map';");
        var html = @"<!doctype html><html><head>
            <script type='importmap'>{""imports"":{""lib"":""./lib-1a2b3c.js""}}</script>
        </head><body>
            <p id='out'>placeholder</p>
            <script>
                import('lib').then(
                    m => { document.getElementById('out').textContent = m.message; },
                    e => { document.getElementById('out').textContent = 'rejected:' + e.name; });
            </script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("dynamic-through-map");
    }

    [SpecFact]
    [Spec("html", ImportMapsUrl, ImportMapsSection)]
    public async Task Invalid_import_map_json_does_not_stop_a_later_module()
    {
        await using var fixture = new ModuleFixture();
        fixture.WriteFile("lib.js", "export const message = 'module-after-bad-map';");
        var html = @"<!doctype html><html><head>
            <script type='importmap'>{ ""imports"": { ""lib"": </script>
        </head><body>
            <p id='out'>placeholder</p>
            <script type='module'>
                import { message } from './lib.js';
                document.getElementById('out').textContent = message;
            </script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("module-after-bad-map");
    }

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/webappapis.html#resolve-a-module-specifier",
        "8.1.5.1 The resolution algorithm")]
    public async Task Unmapped_bare_specifier_is_not_loaded_as_a_relative_url()
    {
        await using var fixture = new ModuleFixture();
        // A sibling file named like the bare specifier: resolving "lib"
        // relative to the document would find and run it.
        fixture.WriteFile("lib", "document.getElementById('bare').textContent = 'ran-relative-file';");
        fixture.WriteFile("ok.js", "export const message = 'second-module-ran';");
        var html = @"<!doctype html><html><body>
            <p id='bare'>bare-untouched</p>
            <p id='caught'>placeholder</p>
            <p id='next'>placeholder</p>
            <script type='module'>
                import 'lib';
            </script>
            <script type='module'>
                import { message } from './ok.js';
                document.getElementById('next').textContent = message;
                try {
                    await import('lib');
                    document.getElementById('caught').textContent = 'resolved';
                } catch (e) {
                    document.getElementById('caught').textContent = 'rejected:' + e.name;
                }
            </script>
        </body></html>";

        var outcome = await fixture.RenderAsync(html);
        outcome.DisplayText.Should().Contain("bare-untouched");
        outcome.DisplayText.Should().Contain("rejected:TypeError");
        outcome.DisplayText.Should().Contain("second-module-ran");
    }

    /// <summary>Temp directory holding the HTML entry plus sibling .js modules,
    /// served over loopback HTTP because modules need CORS, which a file: page never passes.</summary>
    private sealed class ModuleFixture : IAsyncDisposable
    {
        private readonly string _dir =
            Path.Combine(Path.GetTempPath(), $"starling-mod-{Guid.NewGuid():N}");

        public ModuleFixture() => Directory.CreateDirectory(_dir);

        public void WriteFile(string name, string content) =>
            File.WriteAllText(Path.Combine(_dir, name), content);

        public async Task<RenderOutcome> RenderAsync(string html)
        {
            var htmlPath = Path.Combine(_dir, "index.html");
            var pngPath = Path.Combine(_dir, "out.png");
            await File.WriteAllTextAsync(htmlPath, html, CancellationToken.None);

            using var server = await SnapshotHttpServer.StartAsync(_dir);
            var engine = new StarlingEngine();
            var url = $"http://127.0.0.1:{server.Port}/index.html";
            var result = await engine.RenderAsync(url, DefaultOptions, pngPath, CancellationToken.None);
            result.IsOk.Should().BeTrue(result.IsErr ? result.Error.Message : "");
            return result.Value;
        }

        public ValueTask DisposeAsync()
        {
            try
            {
                if (Directory.Exists(_dir))
                {
                    Directory.Delete(_dir, recursive: true);
                }
            }
            catch { /* best-effort */ }
            return ValueTask.CompletedTask;
        }
    }
}
