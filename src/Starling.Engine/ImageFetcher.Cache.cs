// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using Starling.Common.Image;
using Starling.Dom;

namespace Starling.Engine;

internal sealed partial class ImageFetcher
{
    // The decoded images the fetch cache holds, each leased from the page's
    // pixel budget. An image no element, CSS reference or recent request uses
    // is released in least-recently-used order when a new image or a canvas
    // needs room. Release drops the cache's references but not the pixels,
    // because a display list may still draw them. A canvas object that keeps
    // an image, such as an ImageBitmap or pattern, holds a lease on the same
    // charge, which then lasts until that holder lets go too.
    private readonly ConcurrentDictionary<ImageSource, CacheEntry> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _cacheLock = new();
    private long _useClock;

    // Advances at each sweep. An entry layout or paint resolved for CSS since
    // the last sweep counts as in use.
    private long _cssEpoch;

    private sealed class CacheEntry(ImageSource image, PixelLease lease)
    {
        public ImageSource Image { get; } = image;

        public PixelLease Lease { get; } = lease;

        public long LastUse;

        public long LastCssEpoch = -1;

        // An image a one-shot render placed on an element. It lives as long as the page.
        public bool Pinned;

        // Decoded but not yet handed to the element or style that asked for it.
        public bool Fresh = true;

        public readonly List<WeakReference<Element>> Claimants = [];
    }

    // Charges a new image to the budget. The budget asks Reclaim for room when
    // it does not fit. False when it still does not fit.
    private bool Admit(ImageSource image, long bytes)
    {
        // A vector image is charged for its raster at the default size, the
        // same pixels an uncropped ImageBitmap of it shares.
        var pixels = image is VectorImage vector ? vector.PixelsAtConcreteSize(300, 150) : image;
        if (Pixels.TryLease(pixels, bytes) is not { } lease)
        {
            return false;
        }

        lock (_cacheLock)
        {
            _entries[image] = new CacheEntry(image, lease) { LastUse = ++_useClock };
        }

        return true;
    }

    // The budget's request for room, made on the thread that needs it.
    private void Reclaim(long needed)
    {
        if (_disposed)
        {
            return;
        }

        lock (_cacheLock)
        {
            Sweep(needed);
        }
    }

    private void Touch(ImageSource image, bool fromCss)
    {
        if (_entries.TryGetValue(image, out var entry))
        {
            lock (_cacheLock)
            {
                entry.LastUse = ++_useClock;
                if (fromCss)
                {
                    entry.LastCssEpoch = _cssEpoch;
                    entry.Fresh = false;
                }
            }
        }
    }

    private void Claim(ImageSource image, Element element)
    {
        if (_entries.TryGetValue(image, out var entry))
        {
            lock (_cacheLock)
            {
                entry.LastUse = ++_useClock;
                entry.Fresh = false;
                entry.Claimants.RemoveAll(static claimant => !claimant.TryGetTarget(out _));
                entry.Claimants.Add(new WeakReference<Element>(element));
            }
        }
    }

    // A CSS image now waits under its url() text for layout to resolve it.
    private void Settle(ImageSource image)
    {
        if (_entries.TryGetValue(image, out var entry))
        {
            lock (_cacheLock)
            {
                entry.Fresh = false;
            }
        }
    }

    private void Pin(ImageSource image)
    {
        if (_entries.TryGetValue(image, out var entry))
        {
            lock (_cacheLock)
            {
                entry.Pinned = true;
                entry.Fresh = false;
            }
        }
    }

    private bool InUse(CacheEntry entry)
    {
        if (entry.Pinned || entry.Fresh || entry.LastCssEpoch == _cssEpoch)
        {
            return true;
        }

        foreach (var claimant in entry.Claimants)
        {
            if (claimant.TryGetTarget(out var element)
                && ReferenceEquals(HtmlImageElements.CurrentImage(element)?.Image, entry.Image))
            {
                return true;
            }
        }

        return false;
    }

    // Releases unused entries in least-recently-used order until the request fits.
    private void Sweep(long needed)
    {
        var unused = new Queue<CacheEntry>(_entries.Values.Where(entry => !InUse(entry)).OrderBy(static entry => entry.LastUse));
        _cssEpoch++;
        while (unused.Count > 0 && Pixels.UsedBytes + needed > Pixels.CapacityBytes)
        {
            Release(unused.Dequeue());
        }
    }

    private void Release(CacheEntry entry)
    {
        _entries.TryRemove(entry.Image, out _);
        entry.Lease.Release();
        foreach (var (key, fetched) in _fetched)
        {
            if (ReferenceEquals(fetched.Image, entry.Image))
            {
                _fetched.TryRemove(key, out _);
            }
        }

        foreach (var (key, image) in _byUrl)
        {
            if (ReferenceEquals(image, entry.Image))
            {
                _byUrl.TryRemove(key, out _);
                _requestedCssUrls.TryRemove(key, out _);
            }
        }
    }
}
