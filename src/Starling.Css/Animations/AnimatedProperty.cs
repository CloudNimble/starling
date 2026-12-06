// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Properties;

namespace Starling.Css.Animations;

/// <summary>
/// A property that keyframes, transitions and Web Animations address: a
/// standard longhand or a custom property (CSS Properties and Values API 1
/// §2.6). Two keys are equal when they name the same property; custom
/// property names compare case-sensitively.
/// </summary>
public abstract record AnimatedProperty
{
    private static readonly Standard[] StandardKeys = CreateStandardKeys();

    private AnimatedProperty()
    {
    }

    /// <summary>The CSS name, such as <c>background-color</c> or <c>--angle</c>.</summary>
    public abstract string Name { get; }

    /// <summary>The key of a standard longhand.</summary>
    public static Standard For(PropertyId id) => StandardKeys[(int)id];

    /// <summary>The key of the custom property <paramref name="name"/>, which starts with <c>--</c>.</summary>
    public static Custom For(string name) => new(name);

    public static implicit operator AnimatedProperty(PropertyId id) => For(id);

    /// <summary>True when the custom property name starts with <c>--</c>.</summary>
    public static bool IsCustomName(string name) => name.StartsWith("--", StringComparison.Ordinal) && name.Length > 2;

    /// <summary>The key of a standard longhand.</summary>
    public sealed record Standard : AnimatedProperty
    {
        internal Standard(PropertyId id) => Id = id;

        public PropertyId Id { get; }

        public override string Name => PropertyRegistry.Name(Id);

        public override string ToString() => Name;
    }

    /// <summary>The key of a custom property.</summary>
    public sealed record Custom : AnimatedProperty
    {
        public Custom(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            if (!IsCustomName(name))
            {
                throw new ArgumentException("A custom property name starts with --.", nameof(name));
            }

            Name = name;
        }

        public override string Name { get; }

        public override string ToString() => Name;
    }

    /// <summary>True when an animated value of this property can move
    /// geometry. A custom property moves nothing itself; the declarations
    /// that reference it decide.</summary>
    public bool AffectsLayout => this is Standard standard && PropertyRegistry.AffectsLayout(standard.Id);

    private static Standard[] CreateStandardKeys()
    {
        var ids = Enum.GetValues<PropertyId>();
        var keys = new Standard[ids.Length == 0 ? 0 : ids.Max(id => (int)id) + 1];
        foreach (var id in ids)
        {
            keys[(int)id] = new Standard(id);
        }

        return keys;
    }
}
