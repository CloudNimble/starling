// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Css.FontLoading;

public static class DocumentFonts
{
    extension(Document document)
    {
        /// <summary>The document's font source (CSS Font Loading 3 §5 <c>fonts</c>).</summary>
        public FontFaceSet Fonts => FontFaceSet.ForDocument(document);
    }
}
