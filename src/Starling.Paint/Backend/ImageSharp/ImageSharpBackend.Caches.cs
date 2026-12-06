// SPDX-License-Identifier: Apache-2.0
using Starling.Paint.DisplayList;

namespace Starling.Paint.Backend;

/// <summary>
/// The deferred-disposal bag of the ImageSharp paint backend. It does not
/// cross the renderer-neutral seam.
/// </summary>
internal sealed partial class ImageSharpBackend
{
    private sealed class DisposableBag : IDisposable
    {
        private readonly List<IDisposable> _items = [];

        /// <summary>The surfaces a backdrop can read, or null when no backdrop
        /// in the render reads past the surface it paints on.</summary>
        public BackdropSurfaces? Backdrops { get; init; }

        /// <summary>The rasterized layer of each split plane, shared by its pieces for this render.</summary>
        public Dictionary<PlaneLayer, PlaneRaster>? PlaneLayers { get; set; }

        public void Add(IDisposable item)
            => _items.Add(item);

        public void Dispose()
        {
            foreach (var item in _items)
            {
                item.Dispose();
            }
        }
    }
}
