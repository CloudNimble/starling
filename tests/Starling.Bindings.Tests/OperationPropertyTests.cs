// SPDX-License-Identifier: Apache-2.0
using System.Text.Json;
using AwesomeAssertions;
using Starling.Js.Runtime;
using Starling.Spec;

namespace Starling.Bindings.Tests;

/// <summary>Web IDL §3.7: the property attributes of operations.</summary>
[TestClass]
[Spec("webidl", "https://webidl.spec.whatwg.org/#es-operations", "3.7.7")]
public sealed class OperationPropertyTests
{
    [SpecFact]
    public void Every_platform_operation_is_an_enumerable_property()
    {
        var language = new JsRuntime().Realm.GlobalObject.OwnPropertyKeys
            .Where(k => k.IsString).Select(k => k.AsString).ToList();
        using var page = new SessionPage();
        page.Run("var languageGlobals = new Set(" + JsonSerializer.Serialize(language) + ");\n" + """
            var wrong = [];
            function check(owner, label, skipConstructor) {
              for (var key of Object.getOwnPropertyNames(owner)) {
                if (skipConstructor && key === 'constructor') { continue; }
                var d = Object.getOwnPropertyDescriptor(owner, key);
                if ('value' in d && typeof d.value === 'function' && !d.value.hasOwnProperty('prototype') && !d.enumerable) {
                  wrong.push(label + '.' + key);
                }
              }
            }
            for (var name of Object.getOwnPropertyNames(window)) {
              if (languageGlobals.has(name)) { continue; }
              var d = Object.getOwnPropertyDescriptor(window, name);
              if (!('value' in d)) { continue; }
              var v = d.value;
              if (typeof v === 'function' && (v.hasOwnProperty('prototype') || /^[A-Z]/.test(name))) {
                check(v, name, false);
                if (v.prototype && typeof v.prototype === 'object') { check(v.prototype, name + '.prototype', true); }
              } else if (typeof v === 'function') {
                if (!d.enumerable) { wrong.push('window.' + name); }
              } else if (v && typeof v === 'object' && v !== window && /^[A-Z]/.test(name)) {
                check(v, name, false);
              }
            }
            log(wrong.join('\n'));
            """);
        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal(string.Empty);
    }

    [SpecFact]
    public void Constructors_iterators_and_unforgeable_operations_keep_their_own_attributes()
    {
        using var page = new SessionPage();
        page.Run("""
            function attrs(owner, key) {
              var d = Object.getOwnPropertyDescriptor(owner, key);
              return d ? [d.writable, d.enumerable, d.configurable].map(Number).join('') : 'none';
            }
            log([attrs(Node.prototype, 'appendChild'), attrs(Document.prototype, 'constructor'),
              attrs(NodeList.prototype, Symbol.iterator), attrs(NodeList.prototype, 'forEach'),
              attrs(URL, 'canParse'), attrs(window, 'setTimeout'), attrs(location, 'assign'),
              attrs(Location.prototype, 'assign'), attrs(ReadableStream.prototype, Symbol.asyncIterator), attrs(console, 'log')].join());
            """);
        page.Errors.Should().BeEmpty();
        page.Log.Should().Equal("111,101,101,111,111,111,010,none,101,111");
    }
}
