// SPDX-License-Identifier: Apache-2.0
using Starling.Dom.Events;

namespace Starling.Css.FontLoading;

/// <summary>The event a <see cref="FontFaceSet"/> fires as its loads start
/// and finish (CSS Font Loading 3 §3.2).</summary>
public sealed class FontFaceSetLoadEvent : Event
{
    public FontFaceSetLoadEvent(string type, IReadOnlyList<FontFace> fontFaces, EventInit init = default)
        : base(type, init)
    {
        ArgumentNullException.ThrowIfNull(fontFaces);
        FontFaces = fontFaces;
    }

    public IReadOnlyList<FontFace> FontFaces { get; }
}
