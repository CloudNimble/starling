// SPDX-License-Identifier: Apache-2.0
using System.Runtime.CompilerServices;
using Starling.Css.Cssom;
using Starling.Css.FontFace;
using Starling.Css.Media;
using Starling.Css.Parser;
using Starling.Dom;

namespace Starling.Css.FontLoading;

/// <summary>
/// A document's font source (CSS Font Loading 3 §3 and §5.2): the
/// CSS-connected faces of its <c>@font-face</c> rules in document order,
/// then the faces script added, in insertion order.
/// </summary>
/// <remarks>Members run on the document's script thread.</remarks>
public sealed class FontFaceSet
{
    private static readonly ConditionalWeakTable<Document, FontFaceSet> DocumentSets = new();

    // The connected face of each rule, with the src text it was created from.
    // A changed src creates a new face (CSS Font Loading 3 §2.3).
    private static readonly ConditionalWeakTable<CssomFontFaceRule, Connection> Connections = new();

    private readonly Document _document;
    private readonly List<FontFace> _added = [];
    private readonly List<FontFace> _loading = [];
    private readonly List<FontFace> _loaded = [];
    private readonly List<FontFace> _failed = [];
    private List<FontFace> _connected = [];
    private (int StyleSheets, int Mutations, MediaContext Media)? _connectedAt;
    private bool _readyFulfilled = true;

    private sealed record Connection(string Src, FontFace Face);

    private FontFaceSet(Document document)
    {
        _document = document;
    }

    /// <summary>The font source of <paramref name="document"/>.</summary>
    public static FontFaceSet ForDocument(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return DocumentSets.GetValue(document, static d => new FontFaceSet(d));
    }

    public FontFaceSetLoadStatus Status { get; private set; } = FontFaceSetLoadStatus.Loaded;

    /// <summary>The media features that decide which <c>@font-face</c> rules
    /// inside <c>@media</c> rules are connected. The engine sets the
    /// document's viewport; other hosts keep <see cref="MediaContext.Default"/>.</summary>
    public MediaContext Media { get; set; } = MediaContext.Default;

    /// <summary>
    /// Decides whether fetched or binary font data can be used for text. The
    /// structural check is the default; a host that renders text replaces it
    /// with the decode its font registry performs, so a face reports
    /// <c>loaded</c> only when layout and paint can use it.
    /// </summary>
    public Func<byte[], bool> AcceptsFontData { get; set; } = static data => FontData.IsFont(data);

    /// <summary>Advances each time "switch the FontFaceSet to loading"
    /// replaces a fulfilled ready promise with a pending one.</summary>
    public int ReadyCycle { get; private set; }

    /// <summary>True when the current ready promise is fulfilled.</summary>
    public bool IsReady => _readyFulfilled;

    /// <summary>The set entries in iteration order.</summary>
    public IReadOnlyList<FontFace> Entries
    {
        get
        {
            var connected = Connected;
            if (_added.Count == 0)
            {
                return connected;
            }

            var all = new List<FontFace>(connected.Count + _added.Count);
            all.AddRange(connected);
            all.AddRange(_added);
            return all;
        }
    }

    public int Count => Connected.Count + _added.Count;

    /// <summary>Raised by "switch the FontFaceSet to loading". The listener
    /// queues the <c>loading</c> event.</summary>
    public event Action<FontFaceSet>? LoadingStarted;

    /// <summary>Raised by "switch the FontFaceSet to loaded" with the faces
    /// that loaded and failed since the last switch. The ready promise is
    /// fulfilled; the listener queues <c>loadingdone</c> and <c>loadingerror</c>.</summary>
    public event Action<FontFaceSet, IReadOnlyList<FontFace>, IReadOnlyList<FontFace>>? LoadingFinished;

    /// <summary>Raised when the faces available to text layout change: a
    /// loaded face was added or removed, a face in the set loaded, or the
    /// descriptors of a face in the set changed.</summary>
    public event Action<FontFaceSet>? FacesChanged;

    public bool Has(FontFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return _added.Contains(face) || Connected.Contains(face);
    }

    /// <summary><c>add(font)</c>. Throws <c>InvalidModificationError</c> for a
    /// CSS-connected face that is not in this set.</summary>
    public FontFaceSet Add(FontFace font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (Has(font))
        {
            return this;
        }

        if (font.IsCssConnected)
        {
            throw DomException.Create("InvalidModificationError", "A CSS-connected FontFace cannot be added to another set.");
        }

        _added.Add(font);
        font.Join(this);
        if (font.Status == FontFaceLoadStatus.Loading)
        {
            TrackLoading(font);
        }

        if (font.Status == FontFaceLoadStatus.Loaded)
        {
            OnAvailableFacesChanged();
        }

        return this;
    }

    /// <summary><c>delete(font)</c>: false for a CSS-connected face.</summary>
    public bool Delete(FontFace font)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (font.IsCssConnected)
        {
            return false;
        }

        var deleted = _added.Remove(font);
        if (!deleted)
        {
            return false;
        }

        font.Leave(this);
        _loaded.Remove(font);
        _failed.Remove(font);
        if (_loading.Remove(font) && _loading.Count == 0)
        {
            SwitchToLoaded();
        }

        if (font.Status == FontFaceLoadStatus.Loaded)
        {
            OnAvailableFacesChanged();
        }

        return true;
    }

    /// <summary><c>clear()</c>: removes every face that is not CSS-connected.</summary>
    public void Clear()
    {
        var removed = _added.ToArray();
        _added.Clear();
        foreach (var face in removed)
        {
            face.Leave(this);
            _loaded.Remove(face);
            _failed.Remove(face);
        }

        if (_loading.Count > 0)
        {
            _loading.Clear();
            SwitchToLoaded();
        }

        if (Array.Exists(removed, f => f.Status == FontFaceLoadStatus.Loaded))
        {
            OnAvailableFacesChanged();
        }
    }

    /// <summary>
    /// "Find the matching font faces" (CSS Font Loading 3 §3.3) for
    /// <paramref name="font"/>, a <c>font</c> shorthand value, and
    /// <paramref name="text"/>. Throws <c>SyntaxError</c> when
    /// <paramref name="font"/> does not parse or is a CSS-wide keyword.
    /// </summary>
    public IReadOnlyList<FontFace> MatchingFaces(string font, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var query = FontQuery.Parse(font)
            ?? throw DomException.Create("SyntaxError", $"'{font}' is not a valid font value.");
        var entries = Entries;
        var matched = new List<FontFace>();
        foreach (var family in query.Families)
        {
            var faces = new List<FontFace>();
            foreach (var face in entries)
            {
                if (string.Equals(face.FamilyName, family, StringComparison.OrdinalIgnoreCase) && !matched.Contains(face))
                {
                    faces.Add(face);
                }
            }

            FontMatcher.Narrow(faces, query.Selection);
            matched.AddRange(faces);
        }

        matched.RemoveAll(face => !CoversAny(face.UnicodeRanges, text));
        return matched;
    }

    /// <summary><c>check(font, text)</c>: true when no matching face is
    /// unloaded, loading or failed. Throws <c>SyntaxError</c> as
    /// <see cref="MatchingFaces"/> does.</summary>
    public bool Check(string font, string text)
    {
        foreach (var face in MatchingFaces(font, text))
        {
            if (face.Status != FontFaceLoadStatus.Loaded)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The loaded faces script added, for paint. CSS-connected faces
    /// reach paint through the engine's own <c>@font-face</c> fetch.</summary>
    public IEnumerable<FontFace> ScriptLoadedFaces()
    {
        foreach (var face in _added)
        {
            if (face.Status == FontFaceLoadStatus.Loaded && face.Data is not null)
            {
                yield return face;
            }
        }

        foreach (var face in Connected)
        {
            // A connected face that script loaded holds its data; one the
            // engine loaded does not.
            if (face.Status == FontFaceLoadStatus.Loaded && face.Data is not null)
            {
                yield return face;
            }
        }
    }

    internal void OnFaceLoading(FontFace face)
    {
        if (Has(face))
        {
            TrackLoading(face);
        }
    }

    internal void OnFaceSettled(FontFace face, bool loaded)
    {
        if (!Has(face))
        {
            return;
        }

        (loaded ? _loaded : _failed).Add(face);
        if (loaded)
        {
            OnAvailableFacesChanged();
        }

        if (_loading.Remove(face) && _loading.Count == 0)
        {
            SwitchToLoaded();
        }
    }

    internal void OnFaceDescriptorsChanged(FontFace face)
    {
        if (face.Status == FontFaceLoadStatus.Loaded && Has(face))
        {
            OnAvailableFacesChanged();
        }
    }

    private void TrackLoading(FontFace face)
    {
        if (_loading.Contains(face))
        {
            return;
        }

        if (_loading.Count == 0)
        {
            SwitchToLoading();
        }

        _loading.Add(face);
    }

    private void SwitchToLoading()
    {
        Status = FontFaceSetLoadStatus.Loading;
        if (_readyFulfilled)
        {
            _readyFulfilled = false;
            ReadyCycle++;
        }

        LoadingStarted?.Invoke(this);
    }

    private void SwitchToLoaded()
    {
        Status = FontFaceSetLoadStatus.Loaded;
        _readyFulfilled = true;
        var loaded = _loaded.ToArray();
        var failed = _failed.ToArray();
        _loaded.Clear();
        _failed.Clear();
        LoadingFinished?.Invoke(this, loaded, failed);
    }

    private void OnAvailableFacesChanged()
    {
        // Text measurement depends on the available faces, so layout must run again.
        _document.NotifyStyleSheetsChanged();
        FacesChanged?.Invoke(this);
    }

    private static bool CoversAny(UnicodeRangeSet ranges, string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var codePoint = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                ? char.ConvertToUtf32(c, text[++i])
                : c;
            if (ranges.Contains(codePoint))
            {
                return true;
            }
        }

        return false;
    }

    private List<FontFace> Connected
    {
        get
        {
            var version = (_document.StyleSheetVersion, _document.MutationVersion, Media);
            if (_connectedAt != version)
            {
                Reconnect();
                _connectedAt = (_document.StyleSheetVersion, _document.MutationVersion, Media);
            }

            return _connected;
        }
    }

    // CSS Font Loading 3 §5.2: the set entries start with the CSS-connected
    // faces of every @font-face rule in the document's style sheets, in order.
    private void Reconnect()
    {
        var current = new List<FontFace>();
        var sheets = new List<CssomStyleSheet>(_document.StyleSheets);
        sheets.AddRange(_document.AdoptedStyleSheets);

        // An explicit stack: script controls how deeply grouping rules nest.
        var stack = new Stack<IEnumerator<CssomRule>>();
        foreach (var sheet in sheets)
        {
            stack.Push(sheet.Rules.Rules.GetEnumerator());
            while (stack.Count > 0)
            {
                var rules = stack.Peek();
                if (!rules.MoveNext())
                {
                    stack.Pop().Dispose();
                    continue;
                }

                switch (rules.Current)
                {
                    case CssomFontFaceRule fontFace when ConnectedFace(fontFace, fontFace.ParentStyleSheet ?? sheet) is { } face:
                        current.Add(face);
                        break;
                    case CssomImportRule { StyleSheet: { } imported } import when import.CascadeRule is AtRule wrap && ImportApplies(wrap, Media):
                        stack.Push(imported.Rules.Rules.GetEnumerator());
                        break;
                    case CssomGroupingRule group when group.CascadeRule is AtRule atRule && FontFaceParser.AppliesFontFaces(atRule, Media):
                        stack.Push(group.CssRules.Rules.GetEnumerator());
                        break;
                }
            }
        }

        foreach (var old in _connected)
        {
            if (!current.Contains(old))
            {
                Release(old);
            }
        }

        foreach (var face in current)
        {
            face.Join(this);
            if (face.Status == FontFaceLoadStatus.Loading)
            {
                TrackLoading(face);
            }
        }

        _connected = current;
    }

    // The face's rule left the document's sheets, or its src changed and a
    // new face replaced it. Either way the connection ends for good.
    private void Release(FontFace face)
    {
        face.Leave(this);
        if (face.ConnectedRule is { } rule && Connections.TryGetValue(rule, out var connection) && connection.Face == face)
        {
            Connections.Remove(rule);
        }

        face.Disconnect();
        _loaded.Remove(face);
        _failed.Remove(face);
        if (_loading.Remove(face) && _loading.Count == 0)
        {
            SwitchToLoaded();
        }
    }

    // An import wraps its sheet in one block per condition: media, then
    // supports, then layer. Every one of them must hold.
    private static bool ImportApplies(AtRule wrap, MediaContext media)
    {
        for (AtRule? current = wrap; current is not null; current = current.Rules is [AtRule { FromImport: true } inner] ? inner : null)
        {
            if (!FontFaceParser.AppliesFontFaces(current, media))
            {
                return false;
            }
        }

        return true;
    }

    private static FontFace? ConnectedFace(CssomFontFaceRule rule, CssomStyleSheet sheet)
    {
        if (rule.CascadeRule is not AtRule atRule || !FontFaceParser.TryParse(atRule, out var parsed) || parsed is null)
        {
            return null;
        }

        var src = rule.Style.GetPropertyValue("src");
        if (Connections.TryGetValue(rule, out var connection))
        {
            if (connection.Src == src)
            {
                return connection.Face;
            }

            connection.Face.Disconnect();
        }

        var face = FontFace.Connect(rule, parsed.Sources, sheet.Href);
        Connections.AddOrUpdate(rule, new Connection(src, face));
        return face;
    }
}
