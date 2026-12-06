// SPDX-License-Identifier: Apache-2.0
using Starling.Layout.Text;

namespace Starling.Paint.Backend;

/// <summary>
/// Pairs a paint backend with its matching text measurer so layout-time width
/// and raster-time glyphs always come from the same font stack. The registration
/// point a non-ImageSharp backend (e.g. Vello) plugs into — implement this and
/// add a <see cref="PaintBackendKind"/> arm in <see cref="PaintBackendSelector"/>.
/// </summary>
internal interface IPaintBackendFactory
{
    PaintBackendKind Kind { get; }

    /// <summary>
    /// A backend for one paint. <paramref name="backgroundTiles"/> is the
    /// caller's tile cache, which outlives the backend; a backend without
    /// tile rasters ignores it.
    /// </summary>
    IPaintBackend CreateBackend(FontResolver fonts, FontFaceRegistry? webFonts, BackgroundTileCache backgroundTiles);

    ITextMeasurer CreateMeasurer(FontResolver fonts, FontFaceRegistry? webFonts);
}
