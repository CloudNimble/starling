// SPDX-License-Identifier: Apache-2.0
using Starling.Bindings;
using Starling.Dom;

namespace Starling.Js.Hosting;

public sealed class ComputedStyleProperties(ILayoutHost? host, Element element, IReadOnlyList<string> properties)
{
    public string GetPropertyValue(string name) => host?.GetComputedProperty(element, name) ?? string.Empty;
    public bool Has(string name) => GetPropertyValue(name.Trim().ToLowerInvariant()).Length != 0;
    public int Size => Entries().Count();

    public IEnumerable<(string Name, string Value)> Entries()
    {
        foreach (var name in properties)
        {
            var value = GetPropertyValue(name);
            if (value.Length != 0)
            {
                yield return (name, value);
            }
        }
    }
}
