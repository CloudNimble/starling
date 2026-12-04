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
        public string GetPropertyValue(string property) => Get(element, property);
        public void SetProperty(string property, string value, string priority) => Set(element, property, value.Trim());
        public void ClearStyle() => element.RemoveAttribute("style");
        public void DeleteStyleProperty(string property) => Set(element, property, null);

        public void AppendStyleProperty(string property, string value)
        {
            var old = Get(element, property);
            Set(element, property, old.Length == 0 ? value : old + ", " + value);
        }

        public string RemoveProperty(string property)
        {
            var name = NormalizeName(property);
            var old = Get(element, name);
            Set(element, name, null);
            return old;
        }
    }

    /// <summary>CSSOM lowercases a property name unless it is a custom
    /// property: custom property names are case-sensitive.</summary>
    public static string NormalizeName(string property)
    {
        var name = property.Trim();
        return name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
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

            list.Add((NormalizeName(decl[..colon]), decl[(colon + 1)..].Trim()));
        }
        return list;
    }

    public static string Get(Element element, string kebabProp)
    {
        var name = NormalizeName(kebabProp);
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

            if (NormalizeName(decl[..colon]).Equals(name, StringComparison.Ordinal))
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
        var name = NormalizeName(kebabProp);
        var styleAttr = element.GetAttribute("style") ?? "";
        var pairs = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var decl in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = decl.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            pairs[NormalizeName(decl[..colon])] = decl[(colon + 1)..].Trim();
        }
        if (string.IsNullOrEmpty(value))
        {
            pairs.Remove(name);
        }
        else
        {
            pairs[name] = value;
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
