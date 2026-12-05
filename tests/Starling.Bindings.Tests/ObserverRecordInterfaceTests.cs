// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary><c>MutationRecord</c> and <c>IntersectionObserverEntry</c> as Web IDL
/// interfaces with prototype accessors.</summary>
[TestClass]
public sealed class ObserverRecordInterfaceTests
{
    private static string[] Results(string script)
    {
        using var page = new SessionPage();
        page.Run("function out(value) { log(encodeURIComponent(String(value))); }\n"
            + "function err(f) { try { f(); return 'none'; } catch (e) { return e.name; } }\n" + script);
        page.Errors.Should().BeEmpty();
        return [.. page.Log.Select(Uri.UnescapeDataString)];
    }

    [SpecFact]
    [Spec("dom", "https://dom.spec.whatwg.org/#interface-mutationrecord", "4.3.3")]
    public void MutationRecord_is_an_interface_with_NodeList_members()
    {
        Results("""
            var a = document.body.appendChild(document.createElement('div'));
            var mo = new MutationObserver(function () {});
            mo.observe(a, { childList: true, attributes: true, attributeOldValue: true });
            var child = a.appendChild(document.createElement('i'));
            a.setAttribute('k', 'v1');
            a.setAttribute('k', 'v2');
            var records = mo.takeRecords();
            var r = records[0];
            out(r instanceof MutationRecord && Object.prototype.toString.call(r));
            out(Object.getOwnPropertyNames(r).length);
            out(typeof Object.getOwnPropertyDescriptor(MutationRecord.prototype, 'addedNodes').get);
            out(r.addedNodes instanceof NodeList && r.addedNodes === r.addedNodes && r.addedNodes[0] === child);
            out(r.removedNodes instanceof NodeList && r.removedNodes.length);
            out(r.type + ',' + r.target.localName + ',' + r.previousSibling + ',' + r.nextSibling + ',' + r.attributeName + ',' + r.oldValue);
            var attr = records[2];
            out(attr.type + ',' + attr.attributeName + ',' + attr.attributeNamespace + ',' + attr.oldValue + ',' + attr.addedNodes.length);
            var plain = new MutationObserver(function () {});
            plain.observe(a, { attributes: true });
            a.setAttribute('same', 'x');
            a.setAttribute('same', 'y');
            var twins = plain.takeRecords();
            out(twins.length + ',' + (twins[0] !== twins[1]));
            out(err(() => new MutationRecord()));
            out(err(() => Object.getOwnPropertyDescriptor(MutationRecord.prototype, 'type').get.call({})));
            """).Should().Equal(
                "[object MutationRecord]", "0", "function", "true", "0",
                "childList,div,null,null,null,null",
                "attributes,k,null,v1,0",
                "2,true",
                "TypeError", "TypeError");
    }

    [SpecFact]
    [Spec("intersection-observer", "https://w3c.github.io/IntersectionObserver/#intersection-observer-entry", "2.4")]
    public void IntersectionObserverEntry_constructs_from_its_init_dictionary()
    {
        Results("""
            var target = document.body.appendChild(document.createElement('div'));
            var init = {
              time: 12.5, rootBounds: null, boundingClientRect: { x: 1, y: 2, width: 3, height: 4 },
              intersectionRect: { width: 5 }, isIntersecting: true, isVisible: false, intersectionRatio: 0.5, target: target
            };
            var e = new IntersectionObserverEntry(init);
            out(e instanceof IntersectionObserverEntry && Object.getOwnPropertyNames(e).length === 0);
            out(e.time + ',' + e.rootBounds + ',' + e.isIntersecting + ',' + e.isVisible + ',' + e.intersectionRatio + ',' + (e.target === target));
            out(e.boundingClientRect instanceof DOMRectReadOnly && !(e.boundingClientRect instanceof DOMRect));
            out(e.boundingClientRect.right + ',' + e.intersectionRect.width + ',' + e.intersectionRect.x);
            out(e.boundingClientRect === e.boundingClientRect);
            init.rootBounds = { height: 9 };
            out(new IntersectionObserverEntry(init).rootBounds.height);
            out(err(() => IntersectionObserverEntry(init)));
            out(err(() => new IntersectionObserverEntry()));
            var missing = Object.assign({}, init); delete missing.target;
            out(err(() => new IntersectionObserverEntry(missing)));
            out(err(() => new IntersectionObserverEntry(Object.assign({}, init, { target: {} }))));
            out(err(() => new IntersectionObserverEntry(Object.assign({}, init, { time: NaN }))));
            out(IntersectionObserverEntry.length);
            """).Should().Equal("true", "12.5,null,true,false,0.5,true", "true", "4,5,0", "true", "9",
                "TypeError", "TypeError", "TypeError", "TypeError", "TypeError", "1");
    }
}
