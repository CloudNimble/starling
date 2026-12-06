// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>A page's realm and the objects its script made can be collected once the page is gone, while the
/// script's parsed source stays cached for other pages that run it.</summary>
[TestClass]
public sealed class RealmRetentionTests
{
    private const string SharedUrl = "https://example.test/app/shared.js";

    private const string Shared = """
        function sharedWork(n) { var sum = 0; for (var i = 0; i < n; i++) { sum += i * 2; } return sum; }
        function makeCounter() { var count = 0; return function () { count++; return sharedWork(3) + count; }; }
        var probeFn = function () { return sharedWork(4) + document.title.length; };
        var probeClosure = makeCounter();
        for (var i = 0; i < 200; i++) { probeFn(); probeClosure(); }
        document.body.addEventListener('click', probeClosure);
        """;

    [SpecFact]
    [Spec("html", "https://html.spec.whatwg.org/multipage/document-lifecycle.html#destroying-documents", "7.5.10")]
    public void A_closed_page_realm_and_its_script_objects_can_be_collected_while_another_page_runs_the_same_script()
    {
        using var next = new SessionPage();
        var held = RunAndClose();

        next.Session.RunClassicScript(Shared, SharedUrl);
        next.Run("log(String(probeFn()) + ':' + String(probeClosure()))");
        Collect();

        next.Log.Should().Equal("12:207");
        held.Where(static h => h.Ref.TryGetTarget(out _)).Select(static h => h.Name).Should().BeEmpty();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<(string Name, WeakReference<object> Ref)> RunAndClose()
    {
        var page = new SessionPage();
        page.Session.RunClassicScript(Shared, SharedUrl);
        var realm = WindowBinding.ActiveRealm(page.Document)!;
        var function = realm.GlobalObject.Get("probeFn").AsObject;
        var closure = realm.GlobalObject.Get("probeClosure").AsObject;
        var held = new List<(string, WeakReference<object>)>
        {
            ("realm", new(realm)),
            ("global", new(realm.GlobalObject)),
            ("page function", new(function)),
            ("page closure", new(closure)),
            ("document", new(page.Document)),
        };
        function.Should().BeAssignableTo<JsFunction>().Which.Realm.Should().BeSameAs(realm);
        page.Dispose();
        return held;
    }

    private static void Collect()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }
}
