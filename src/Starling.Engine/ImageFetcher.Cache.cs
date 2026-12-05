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
    // cache's references but not the pixels, because a display list or canvas
    // object may still draw them. An image handed to a canvas, which an
    // ImageBitmap or pattern can keep, stays charged until the garbage collector
    // frees it, so script that keeps released images alive runs out of budget.
    // Finding out needs a forced collection, which runs at most once per
    // BytesPerForcedCollection of decoded pixels offered to the cache, so its
    // cost stays proportional to decoding work.
    private const long BytesPerForcedCollection = 16L * 1024 * 1024;

    private readonly ConcurrentDictionary<DecodedImage, CacheEntry> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly List<(WeakReference<DecodedImage> Image, long Bytes)> _released = [];
    private readonly Lock _cacheLock = new();
    private long _useClock;
    private long _offeredSinceCollection = BytesPerForcedCollection;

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

        public bool HandedToCanvas;

        public readonly List<WeakReference<Element>> Claimants = [];
    }

    // Charges a new image to the budget, releasing unused ones first when it
    // does not fit. False when it still does not fit.
    private bool Admit(DecodedImage image, long bytes)
    {
        lock (_cacheLock)
        {
            _offeredSinceCollection += bytes;
            if (_decodedBytes + bytes > _limits.MaxDecodedBytes)
            {
                PruneReleased();
            }

            if (_decodedBytes + bytes > _limits.MaxDecodedBytes)
            {
                Sweep(bytes);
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

    /// <summary>Marks <paramref name="image"/> as given to a canvas, which may keep it past its release.</summary>
    public DecodedImage HandToCanvas(DecodedImage image)
    {
        if (_entries.TryGetValue(image, out var entry))
        {
            lock (_cacheLock)
            {
                entry.HandedToCanvas = true;
            }
        }

        return image;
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

    // Releases unused entries in least-recently-used order until the new image
    // fits. A released image whose pixels are still referenced stays charged, so
    // a round collects garbage, when the bound allows, and the next releases
    // more when the first ones live on.
    private void Sweep(long needed)
    {
        const int MaxRounds = 3;
        var unused = new Queue<CacheEntry>(_entries.Values.Where(entry => !InUse(entry)).OrderBy(static entry => entry.LastUse));
        _cssEpoch++;
        for (var round = 0; round < MaxRounds && _decodedBytes + needed > _limits.MaxDecodedBytes; round++)
        {
            var freed = 0L;
            while (unused.Count > 0 && _decodedBytes - freed + needed > _limits.MaxDecodedBytes)
            {
                var entry = unused.Dequeue();
                Release(entry);
                freed += entry.Bytes;
            }

            if (_released.Count == 0 || _offeredSinceCollection < BytesPerForcedCollection)
            {
                return;
            }

            _offeredSinceCollection = 0;
            GC.Collect();
            PruneReleased();
            if (unused.Count == 0)
            {
                return;
            }
        }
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
        if (entry.HandedToCanvas)
        {
            _released.Add((new WeakReference<DecodedImage>(entry.Image), entry.Bytes));
        }
        else
        {
            _decodedBytes -= entry.Bytes;
        }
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
