// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Js.Hosting.IndexedDb;

/// <summary>A key range (IndexedDB §2.9). A null bound is unbounded on that
/// side. The lower bound is never greater than the upper bound.</summary>
public sealed class IdbKeyRange
{
    private IdbKeyRange(IdbKey? lower, IdbKey? upper, bool lowerOpen, bool upperOpen)
    {
        LowerBound = lower;
        UpperBound = upper;
        LowerOpen = lowerOpen;
        UpperOpen = upperOpen;
    }

    public static IdbKeyRange Unbounded { get; } = new(null, null, false, false);

    public IdbKey? LowerBound { get; }

    public IdbKey? UpperBound { get; }

    public bool LowerOpen { get; }

    public bool UpperOpen { get; }

    public static IdbKeyRange Only(IdbKey key) => new(key, key, false, false);

    public static IdbKeyRange AtLeast(IdbKey lower, bool open) => new(lower, null, open, true);

    public static IdbKeyRange AtMost(IdbKey upper, bool open) => new(null, upper, true, open);

    /// <summary>Throws a <c>DataError</c> when the range would hold no key: when
    /// <paramref name="lower"/> is greater than <paramref name="upper"/>, or the
    /// bounds are equal and either is open.</summary>
    public static IdbKeyRange Between(IdbKey lower, IdbKey upper, bool lowerOpen, bool upperOpen)
    {
        var c = lower.CompareTo(upper);
        if (c > 0 || (c == 0 && (lowerOpen || upperOpen)))
        {
            throw DomException.Create("DataError", "The range holds no key.");
        }

        return new(lower, upper, lowerOpen, upperOpen);
    }

    /// <summary>IndexedDB §2.9: whether <paramref name="key"/> is in this range.</summary>
    public bool Includes(IdbKey key) => !IsBelow(key) && !IsAbove(key);

    /// <summary>True when <paramref name="key"/> sorts before the lower bound.</summary>
    internal bool IsBelow(IdbKey key)
    {
        if (LowerBound is null)
        {
            return false;
        }

        var c = LowerBound.CompareTo(key);
        return c > 0 || (c == 0 && LowerOpen);
    }

    /// <summary>True when <paramref name="key"/> sorts after the upper bound.</summary>
    internal bool IsAbove(IdbKey key)
    {
        if (UpperBound is null)
        {
            return false;
        }

        var c = UpperBound.CompareTo(key);
        return c < 0 || (c == 0 && UpperOpen);
    }
}
