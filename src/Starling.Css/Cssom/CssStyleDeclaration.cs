// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Properties;
using Starling.Dom;

namespace Starling.Css.Cssom;

/// <summary>A CSS declaration block as script sees it (CSSOM §6.7
/// CSSStyleDeclaration): a style rule's block, an element's inline style, or
/// a computed style.</summary>
public abstract class CssStyleDeclaration
{
    public abstract string CssText { get; set; }

    /// <summary>The number of declarations.</summary>
    public abstract int Count { get; }

    /// <summary>The property name of the declaration at <paramref name="index"/>;
    /// empty when the index is out of range.</summary>
    public abstract string ItemName(int index);

    /// <summary>The value of <paramref name="property"/>; empty when the block
    /// does not declare it.</summary>
    public abstract string GetPropertyValue(string property);

    public abstract string GetPropertyPriority(string property);

    public abstract void SetProperty(string property, string value, string? priority);

    public abstract string RemoveProperty(string property);

    /// <summary>The style rule that owns the block; null for inline and computed style.</summary>
    public virtual CssomStyleRule? ParentRule => null;
}

/// <summary>A declaration block with an attribute per supported property
/// (CSSOM §6.7.1 CSSStyleProperties).</summary>
public abstract class CssStyleProperties : CssStyleDeclaration
{
    /// <summary>Each IDL attribute that CSSOM §6.7.1 defines for a property in
    /// <see cref="PropertyRegistry.SupportedNames"/>, with the property it reads.
    /// The camel-cased attribute of a <c>-webkit-</c> property starts with
    /// <c>Webkit</c>, its webkit-cased attribute with <c>webkit</c>.</summary>
    public static IReadOnlyList<(string Attribute, string Property)> Attributes { get; } = BuildAttributes();

    public string CssFloat
    {
        get => GetPropertyValue("float");
        set => SetProperty("float", value, string.Empty);
    }

    private static List<(string Attribute, string Property)> BuildAttributes()
    {
        const string webkit = "-webkit-";
        var attributes = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in PropertyRegistry.SupportedNames)
        {
            Add(ToIdlAttribute(property, lowercaseFirst: false), property);
            if (property.StartsWith(webkit, StringComparison.Ordinal))
            {
                Add(ToIdlAttribute(property, lowercaseFirst: true), property);
            }

            if (property.Contains('-', StringComparison.Ordinal))
            {
                Add(property, property);
            }
        }

        return attributes;

        void Add(string attribute, string property)
        {
            if (seen.Add(attribute))
            {
                attributes.Add((attribute, property));
            }
        }
    }

    // CSSOM §6.7.1 "CSS property to IDL attribute".
    private static string ToIdlAttribute(string property, bool lowercaseFirst)
    {
        var name = lowercaseFirst ? property[1..] : property;
        var result = new System.Text.StringBuilder(name.Length);
        var upperNext = false;
        foreach (var c in name)
        {
            if (c == '-')
            {
                upperNext = true;
                continue;
            }

            result.Append(upperNext ? char.ToUpperInvariant(c) : c);
            upperNext = false;
        }

        return result.ToString();
    }
}

/// <summary>The inline style of an element, read and written through its
/// <c>style</c> attribute.</summary>
public sealed class InlineStyleDeclaration(Element element) : CssStyleProperties
{
    public override string CssText
    {
        get => element.CssText;
        set => element.CssText = value;
    }

    public override int Count => InlineStyleProperties.Entries(element).Count;

    public override string ItemName(int index)
    {
        var entries = InlineStyleProperties.Entries(element);
        return index >= 0 && index < entries.Count ? entries[index].Name : string.Empty;
    }

    public override string GetPropertyValue(string property) => element.GetPropertyValue(property);

    public override string GetPropertyPriority(string property) => string.Empty;

    public override void SetProperty(string property, string value, string? priority) =>
        element.SetProperty(property, value, priority ?? string.Empty);

    public override string RemoveProperty(string property) => element.RemoveProperty(property);
}

/// <summary>The resolved style of an element or pseudo-element (CSSOM §9
/// getComputedStyle). It lists every longhand and cannot be modified.</summary>
public sealed class ComputedStyleDeclaration : CssStyleProperties
{
    private readonly Func<string, string> _resolve;
    private readonly IReadOnlyList<string> _longhands;

    /// <summary>The style that <paramref name="resolve"/> reads.</summary>
    /// <param name="resolve">The resolved value of a longhand or custom
    /// property, by name; empty when the property has none.</param>
    public ComputedStyleDeclaration(Func<string, string> resolve)
        : this(resolve, PropertyRegistry.LonghandNames)
    {
    }

    private ComputedStyleDeclaration(Func<string, string> resolve, IReadOnlyList<string> longhands)
    {
        _resolve = resolve;
        _longhands = longhands;
    }

    /// <summary>The declaration of a pseudo-element that does not exist: it
    /// has no declarations.</summary>
    public static ComputedStyleDeclaration Empty() => new(_ => string.Empty, []);

    public override string CssText
    {
        get => string.Empty;
        set => throw ReadOnly();
    }

    public override int Count => _longhands.Count;

    public override string ItemName(int index) =>
        index >= 0 && index < _longhands.Count ? _longhands[index] : string.Empty;

    public override string GetPropertyValue(string property)
    {
        if (property.StartsWith("--", StringComparison.Ordinal))
        {
            return _resolve(property);
        }

        var name = property.ToLowerInvariant();
        if (PropertyRegistry.TryGetPropertyId(name, out _))
        {
            return _resolve(name);
        }

        return PropertyRegistry.TryGetLonghands(name, out var longhands)
            ? ShorthandSerializer.Serialize(name, longhands, id => _resolve(PropertyRegistry.Name(id)))
            : string.Empty;
    }

    public override string GetPropertyPriority(string property) => string.Empty;

    public override void SetProperty(string property, string value, string? priority) => throw ReadOnly();

    public override string RemoveProperty(string property) => throw ReadOnly();

    private static DomException ReadOnly() =>
        DomException.Create("NoModificationAllowedError", "A computed style declaration cannot be modified.");
}
