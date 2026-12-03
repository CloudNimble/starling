// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Css.Cssom;

public static class InlineStyleProperties
{
    extension(Element element)
    {
        public string CssText
        {
            get => element.GetAttribute("style") ?? string.Empty;
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    element.ClearStyle();
                }
                else
                {
                    element.SetAttribute("style", value);
                }
            }
        }

        public int InlinePropertyCount => Entries(element).Count;
        public bool HasStyleProperty(string property) => element.GetPropertyValue(property).Length != 0;
        public string GetPropertyValue(string property) => Get(element, property.Trim().ToLowerInvariant());
        public void SetProperty(string property, string value, string priority) => Set(element, property.Trim().ToLowerInvariant(), value.Trim());
        public void ClearStyle() => element.RemoveAttribute("style");
        public void DeleteStyleProperty(string property) => Set(element, property.Trim().ToLowerInvariant(), null);

        public void AppendStyleProperty(string property, string value)
        {
            var old = Get(element, property);
            Set(element, property, old.Length == 0 ? value : old + ", " + value);
        }

        public string RemoveProperty(string property)
        {
            var name = property.Trim().ToLowerInvariant();
            var old = Get(element, name);
            Set(element, name, null);
            return old;
        }
    }

    public static List<(string Name, string Value)> Entries(Element element)
    {
        var list = new List<(string, string)>();
        var styleAttr = element.GetAttribute("style");
        if (string.IsNullOrEmpty(styleAttr))
        {
            return list;
        }

        foreach (var decl in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = decl.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            list.Add((decl[..colon].Trim().ToLowerInvariant(), decl[(colon + 1)..].Trim()));
        }
        return list;
    }

    public static string Get(Element element, string kebabProp)
    {
        var styleAttr = element.GetAttribute("style");
        if (string.IsNullOrEmpty(styleAttr))
        {
            return "";
        }

        foreach (var decl in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = decl.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            if (decl.AsSpan(0, colon).Trim().Equals(kebabProp, StringComparison.OrdinalIgnoreCase))
            {
                return decl[(colon + 1)..].Trim();
            }
        }
        return "";
    }

    /// <summary>Set (or remove when <paramref name="value"/> is null/"") a
    /// single property in the element's inline style attribute.</summary>
    public static void Set(Element element, string kebabProp, string? value)
    {
        var styleAttr = element.GetAttribute("style") ?? "";
        var pairs = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var decl in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = decl.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            pairs[decl[..colon].Trim().ToLowerInvariant()] = decl[(colon + 1)..].Trim();
        }
        if (string.IsNullOrEmpty(value))
        {
            pairs.Remove(kebabProp);
        }
        else
        {
            pairs[kebabProp] = value;
        }
        if (pairs.Count == 0)
        {
            element.RemoveAttribute("style");
        }
        else
        {
            element.SetAttribute("style", string.Join("; ", pairs.Select(p => $"{p.Key}: {p.Value}")));
        }
    }
}
