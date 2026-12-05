// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using Starling.Common.Image;
using Starling.Dom;

namespace Starling.Engine;

internal sealed partial class ImageFetcher
{
    // The decoded images the fetch cache holds, charged against MaxDecodedBytes.
    // An image no element, CSS reference or recent request uses is released in
    // least-recently-used order when a new one needs room. Release drops the
    // cache's references but not the pixels, because an ImageBitmap, a canvas
    // pattern or a display list may still draw them. The charge stays until the
    // garbage collector frees them, so script that keeps released images alive
    // still runs out of budget.
    private readonly ConcurrentDictionary<DecodedImage, CacheEntry> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly List<(WeakReference<DecodedImage> Image, long Bytes)> _released = [];
    private readonly Lock _cacheLock = new();
    private long _useClock;

    // Advances at each sweep. An entry layout or paint resolved for CSS since
    // the last sweep counts as in use.
    private long _cssEpoch;

    private sealed class CacheEntry(DecodedImage image, long bytes)
    {
        public DecodedImage Image { get; } = image;

        public long Bytes { get; } = bytes;

        public long LastUse;

        public long LastCssEpoch = -1;

        // An image a one-shot render placed on an element. It lives as long as the page.
        public bool Pinned;

        // Decoded but not yet handed to the element or style that asked for it.
        public bool Fresh = true;

        public readonly List<WeakReference<Element>> Claimants = [];
    }

    // Charges a new image to the budget, releasing unused ones first when it
    // does not fit. False when it still does not fit.
    private bool Admit(DecodedImage image, long bytes)
    {
        lock (_cacheLock)
        {
            if (_decodedBytes + bytes > _limits.MaxDecodedBytes)
            {
                PruneReleased();
            }

            if (_decodedBytes + bytes > _limits.MaxDecodedBytes)
            {
                Sweep(bytes);

                // The released images may only be waiting for a collection.
                if (_released.Count > 0)
                {
                    GC.Collect();
                    PruneReleased();
                }
            }

            if (_decodedBytes + bytes > _limits.MaxDecodedBytes)
            {
                return false;
            }

            _decodedBytes += bytes;
            _entries[image] = new CacheEntry(image, bytes) { LastUse = ++_useClock };
            return true;
        }
    }

    private void Touch(DecodedImage image, bool fromCss)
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

    private void Claim(DecodedImage image, Element element)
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
    private void Settle(DecodedImage image)
    {
        if (_entries.TryGetValue(image, out var entry))
        {
            lock (_cacheLock)
            {
                entry.Fresh = false;
            }
        }
    }

    private void Pin(DecodedImage image)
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

    private void Sweep(long needed)
    {
        var unused = _entries.Values.Where(entry => !InUse(entry)).OrderBy(static entry => entry.LastUse).ToList();
        var freed = 0L;
        foreach (var entry in unused)
        {
            if (_decodedBytes - freed + needed <= _limits.MaxDecodedBytes)
            {
                break;
            }

            Release(entry);
            freed += entry.Bytes;
        }

        _cssEpoch++;
    }

    private void PruneReleased()
    {
        _released.RemoveAll(released =>
        {
            if (released.Image.TryGetTarget(out _))
            {
                return false;
            }

            _decodedBytes -= released.Bytes;
            return true;
        });
    }

    private void Release(CacheEntry entry)
    {
        _entries.TryRemove(entry.Image, out _);
        _released.Add((new WeakReference<DecodedImage>(entry.Image), entry.Bytes));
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
