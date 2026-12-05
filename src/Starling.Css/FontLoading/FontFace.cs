// SPDX-License-Identifier: Apache-2.0
using Starling.Css.Cssom;
using Starling.Css.FontFace;
using Starling.Css.Selectors;
using Starling.Dom;

namespace Starling.Css.FontLoading;

/// <summary>
/// One font face (CSS Font Loading 3 §2). A face constructed by script owns its
/// descriptors. A CSS-connected face reads and writes the descriptors of its
/// <c>@font-face</c> rule, so the rule and the face never disagree.
/// </summary>
/// <remarks>Members run on the script thread of the document that uses the face.</remarks>
public sealed class FontFace
{
    private readonly FontFaceOrigin _origin;
    private DescriptorStore _descriptors;
    private LoadState _state = new LoadState.Unloaded();
    private readonly List<FontFaceSet> _sets = [];

    private FontFace(FontFaceOrigin origin, DescriptorStore descriptors)
    {
        _origin = origin;
        _descriptors = descriptors;
    }

    /// <summary>
    /// The <c>FontFace(family, source, descriptors)</c> constructor steps that
    /// run synchronously. A <paramref name="source"/> string is parsed as a
    /// <c>src</c> descriptor; relative URLs resolve against
    /// <paramref name="baseUrl"/>. When any value fails to parse, the face's
    /// attributes are empty and its status is <c>error</c> with a
    /// <see cref="FontFaceLoadError.Syntax"/> error.
    /// </summary>
    public static FontFace Create(string family, string source, FontFaceInit descriptors, string? baseUrl)
    {
        ArgumentNullException.ThrowIfNull(source);
        var sources = FontValueReader.Parse(source) is { } values ? FontFaceParser.ParseSrc(values) : [];
        return Create(family, descriptors, sources.Count > 0 ? new FontFaceOrigin.Urls(sources, baseUrl) : null);
    }

    /// <summary>The constructor steps for a binary <paramref name="data"/>
    /// source. The data is parsed by <see cref="BeginDataLoad"/> and
    /// <see cref="CompleteDataLoad"/>, which the caller runs as tasks.</summary>
    public static FontFace Create(string family, byte[] data, FontFaceInit descriptors)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Create(family, descriptors, new FontFaceOrigin.Data(data));
    }

    private static FontFace Create(string family, FontFaceInit init, FontFaceOrigin? origin)
    {
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(init);
        var values = new Dictionary<FontFaceDescriptor, string>();
        var valid = origin is not null;
        foreach (var descriptor in FontFaceDescriptors.All)
        {
            var text = descriptor == FontFaceDescriptor.Family ? family : init.Get(descriptor);
            if (FontFaceDescriptorParser.Parse(descriptor, text) is { } parsed)
            {
                values[descriptor] = parsed;
            }
            else
            {
                valid = false;
            }
        }

        if (!valid)
        {
            var empty = FontFaceDescriptors.All.ToDictionary(d => d, _ => string.Empty);
            return new FontFace(new FontFaceOrigin.Invalid(), new DescriptorStore.Own(empty))
            {
                _state = new LoadState.Failed(FontFaceLoadError.Syntax),
            };
        }

        return new FontFace(origin!, new DescriptorStore.Own(values));
    }

    internal static FontFace Connect(CssomFontFaceRule rule, IReadOnlyList<FontFaceSource> sources, string? baseUrl) =>
        new(new FontFaceOrigin.Urls(sources, baseUrl), new DescriptorStore.Connected(rule));

    /// <summary>True while an <c>@font-face</c> rule defines this face.</summary>
    public bool IsCssConnected => _descriptors is DescriptorStore.Connected;

    /// <summary>The rule this face is connected to, or null.</summary>
    internal CssomFontFaceRule? ConnectedRule => (_descriptors as DescriptorStore.Connected)?.Rule;

    /// <summary>The <c>src</c> entries of a URL-based face; empty for binary data.</summary>
    public IReadOnlyList<FontFaceSource> Sources => (_origin as FontFaceOrigin.Urls)?.Sources ?? [];

    /// <summary>The URL that relative <see cref="Sources"/> resolve against;
    /// null means the document's base URL.</summary>
    public string? BaseUrl => (_origin as FontFaceOrigin.Urls)?.BaseUrl;

    public string Family { get => Get(FontFaceDescriptor.Family); set => Set(FontFaceDescriptor.Family, value); }

    public string Style { get => Get(FontFaceDescriptor.Style); set => Set(FontFaceDescriptor.Style, value); }

    public string Weight { get => Get(FontFaceDescriptor.Weight); set => Set(FontFaceDescriptor.Weight, value); }

    public string Stretch { get => Get(FontFaceDescriptor.Stretch); set => Set(FontFaceDescriptor.Stretch, value); }

    public string UnicodeRange { get => Get(FontFaceDescriptor.UnicodeRange); set => Set(FontFaceDescriptor.UnicodeRange, value); }

    public string FeatureSettings { get => Get(FontFaceDescriptor.FeatureSettings); set => Set(FontFaceDescriptor.FeatureSettings, value); }

    public string VariationSettings { get => Get(FontFaceDescriptor.VariationSettings); set => Set(FontFaceDescriptor.VariationSettings, value); }

    public string Display { get => Get(FontFaceDescriptor.Display); set => Set(FontFaceDescriptor.Display, value); }

    public string AscentOverride { get => Get(FontFaceDescriptor.AscentOverride); set => Set(FontFaceDescriptor.AscentOverride, value); }

    public string DescentOverride { get => Get(FontFaceDescriptor.DescentOverride); set => Set(FontFaceDescriptor.DescentOverride, value); }

    public string LineGapOverride { get => Get(FontFaceDescriptor.LineGapOverride); set => Set(FontFaceDescriptor.LineGapOverride, value); }

    /// <summary>The family name used for matching.</summary>
    public string FamilyName => Family;

    /// <summary>True when the face's weight range reaches the bold threshold (600).</summary>
    public bool IsBold => FontFaceDescriptorParser.WeightRange(Weight).Max >= 600;

    /// <summary>True for an italic or oblique face.</summary>
    public bool IsItalic => FontFaceDescriptorParser.SlopeOf(Style) is not FontSlope.Upright;

    /// <summary>The code points the face covers.</summary>
    public UnicodeRangeSet UnicodeRanges =>
        UnicodeRange.Length == 0 ? UnicodeRangeSet.Full : FontFaceDescriptorParser.UnicodeRanges(UnicodeRange);

    public FontFaceLoadStatus Status => _state switch
    {
        LoadState.Unloaded => FontFaceLoadStatus.Unloaded,
        LoadState.Loading => FontFaceLoadStatus.Loading,
        LoadState.Loaded => FontFaceLoadStatus.Loaded,
        _ => FontFaceLoadStatus.Error,
    };

    /// <summary>The font file that loaded, or null. A face that the engine
    /// loaded from its <c>@font-face</c> rule has no data here: the engine
    /// registered the font for paint itself.</summary>
    public byte[]? Data => (_state as LoadState.Loaded)?.Data;

    /// <summary>Why the face failed, or null unless its status is <c>error</c>.</summary>
    public FontFaceLoadError? Error => (_state as LoadState.Failed)?.Error;

    /// <summary>Raised after <see cref="Status"/> or a descriptor changes.</summary>
    public event Action<FontFace>? Changed;

    /// <summary>
    /// The synchronous steps of <c>load()</c>: a URL-based face in the
    /// <c>unloaded</c> state moves to <c>loading</c> and returns true. The
    /// caller then fetches <see cref="Sources"/> and reports the result with
    /// <see cref="CompleteLoad"/> or <see cref="FailLoad"/>.
    /// </summary>
    public bool TryBeginLoad()
    {
        if (_origin is not FontFaceOrigin.Urls || _state is not LoadState.Unloaded)
        {
            return false;
        }

        StartLoading();
        return true;
    }

    /// <summary>The first task of a binary face: status becomes <c>loading</c>.</summary>
    public void BeginDataLoad()
    {
        if (_origin is FontFaceOrigin.Data && _state is LoadState.Unloaded)
        {
            StartLoading();
        }
    }

    /// <summary>The second task of a binary face: <paramref name="accepts"/>
    /// takes the data as a font, or the face fails with
    /// <see cref="FontFaceLoadError.Syntax"/>.</summary>
    public void CompleteDataLoad(Func<byte[], bool> accepts)
    {
        ArgumentNullException.ThrowIfNull(accepts);
        if (_origin is not FontFaceOrigin.Data data || _state is not LoadState.Loading)
        {
            return;
        }

        if (accepts(data.Bytes))
        {
            Settle(new LoadState.Loaded(data.Bytes));
        }
        else
        {
            Settle(new LoadState.Failed(FontFaceLoadError.Syntax));
        }
    }

    /// <summary>A URL load fetched <paramref name="data"/> from one source.
    /// Returns false, and leaves the face loading, when
    /// <paramref name="accepts"/> rejects the data; the caller tries the next
    /// source.</summary>
    public bool CompleteLoad(byte[] data, Func<byte[], bool> accepts)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(accepts);
        if (_state is not LoadState.Loading || !accepts(data))
        {
            return false;
        }

        Settle(new LoadState.Loaded(data));
        return true;
    }

    /// <summary>No source of a URL load produced a font.</summary>
    public void FailLoad()
    {
        if (_state is LoadState.Loading)
        {
            Settle(new LoadState.Failed(FontFaceLoadError.Network));
        }
    }

    /// <summary>
    /// Records the engine's own load of a CSS-connected face's
    /// <c>@font-face</c> rule (CSS Font Loading 3 §2.2: the user agent loads
    /// faces it needs as if it called <c>load()</c>). The engine registered
    /// the font for paint, so <see cref="Data"/> stays null.
    /// </summary>
    public void RecordUserAgentLoad(bool loaded)
    {
        if (_state is not (LoadState.Unloaded or LoadState.Loading))
        {
            return;
        }

        if (_state is LoadState.Unloaded)
        {
            StartLoading();
        }

        Settle(loaded ? new LoadState.Loaded(null) : new LoadState.Failed(FontFaceLoadError.Network));
    }

    internal IReadOnlyList<FontFaceSet> Sets => _sets;

    internal void Join(FontFaceSet set)
    {
        if (!_sets.Contains(set))
        {
            _sets.Add(set);
        }
    }

    internal void Leave(FontFaceSet set) => _sets.Remove(set);

    /// <summary>Ends the CSS connection: the face keeps its current
    /// descriptors as its own.</summary>
    internal void Disconnect()
    {
        if (_descriptors is DescriptorStore.Connected)
        {
            _descriptors = new DescriptorStore.Own(FontFaceDescriptors.All.ToDictionary(d => d, Get));
        }
    }

    private void StartLoading()
    {
        _state = new LoadState.Loading();
        foreach (var set in _sets.ToArray())
        {
            set.OnFaceLoading(this);
        }

        Changed?.Invoke(this);
    }

    private void Settle(LoadState state)
    {
        _state = state;
        foreach (var set in _sets.ToArray())
        {
            set.OnFaceSettled(this, state is LoadState.Loaded);
        }

        Changed?.Invoke(this);
    }

    private string Get(FontFaceDescriptor descriptor) => _descriptors switch
    {
        DescriptorStore.Own own => own.Values.GetValueOrDefault(descriptor, FontFaceDescriptors.Default(descriptor)),
        DescriptorStore.Connected connected => ReadRule(connected.Rule, descriptor),
        _ => string.Empty,
    };

    private void Set(FontFaceDescriptor descriptor, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var parsed = FontFaceDescriptorParser.Parse(descriptor, value)
            ?? throw DomException.Create("SyntaxError", $"'{value}' is not a valid {FontFaceDescriptors.CssName(descriptor)} descriptor.");
        switch (_descriptors)
        {
            case DescriptorStore.Own own:
                own.Values[descriptor] = parsed;
                break;
            case DescriptorStore.Connected connected:
                if (descriptor == FontFaceDescriptor.Family)
                {
                    parsed = SelectorSerializer.SerializeString(parsed);
                }

                var name = descriptor == FontFaceDescriptor.Stretch && connected.Rule.Style.GetPropertyValue("font-width").Length > 0
                    ? "font-width"
                    : FontFaceDescriptors.CssName(descriptor);
                connected.Rule.Style.SetProperty(name, parsed, string.Empty);
                break;
        }

        foreach (var set in _sets.ToArray())
        {
            set.OnFaceDescriptorsChanged(this);
        }

        Changed?.Invoke(this);
    }

    private static string ReadRule(CssomFontFaceRule rule, FontFaceDescriptor descriptor)
    {
        var text = rule.Style.GetPropertyValue(FontFaceDescriptors.CssName(descriptor));
        if (text.Length == 0 && descriptor == FontFaceDescriptor.Stretch)
        {
            text = rule.Style.GetPropertyValue("font-width");
        }

        // A face's family is the name itself; the rule holds it in CSS syntax.
        if (descriptor == FontFaceDescriptor.Family)
        {
            return FontFaceDescriptorParser.FamilyNameOf(text);
        }

        return text.Length > 0 && FontFaceDescriptorParser.Parse(descriptor, text) is { } parsed
            ? parsed
            : FontFaceDescriptors.Default(descriptor);
    }

    private abstract record FontFaceOrigin
    {
        public sealed record Urls(IReadOnlyList<FontFaceSource> Sources, string? BaseUrl) : FontFaceOrigin;

        public sealed record Data(byte[] Bytes) : FontFaceOrigin;

        /// <summary>A constructor argument failed to parse.</summary>
        public sealed record Invalid : FontFaceOrigin;
    }

    private abstract record DescriptorStore
    {
        public sealed record Own(Dictionary<FontFaceDescriptor, string> Values) : DescriptorStore;

        public sealed record Connected(CssomFontFaceRule Rule) : DescriptorStore;
    }

    private abstract record LoadState
    {
        public sealed record Unloaded : LoadState;

        public sealed record Loading : LoadState;

        /// <summary><paramref name="Data"/> is null when the engine loaded the face.</summary>
        public sealed record Loaded(byte[]? Data) : LoadState;

        public sealed record Failed(FontFaceLoadError Error) : LoadState;
    }
}

/// <summary>Why a face's status is <c>error</c>: the DOMException name its
/// <c>loaded</c> promise rejects with.</summary>
public enum FontFaceLoadError
{
    Unknown = 0,

    /// <summary>A constructor argument or binary data failed to parse: <c>SyntaxError</c>.</summary>
    Syntax,

    /// <summary>No <c>src</c> entry loaded: <c>NetworkError</c>.</summary>
    Network,
}

/// <summary>The <c>FontFaceDescriptors</c> dictionary, with its IDL defaults.</summary>
public sealed record FontFaceInit
{
    public string Style { get; init; } = "normal";

    public string Weight { get; init; } = "normal";

    public string Stretch { get; init; } = "normal";

    public string UnicodeRange { get; init; } = "U+0-10FFFF";

    public string FeatureSettings { get; init; } = "normal";

    public string VariationSettings { get; init; } = "normal";

    public string Display { get; init; } = "auto";

    public string AscentOverride { get; init; } = "normal";

    public string DescentOverride { get; init; } = "normal";

    public string LineGapOverride { get; init; } = "normal";

    internal string Get(FontFaceDescriptor descriptor) => descriptor switch
    {
        FontFaceDescriptor.Style => Style,
        FontFaceDescriptor.Weight => Weight,
        FontFaceDescriptor.Stretch => Stretch,
        FontFaceDescriptor.UnicodeRange => UnicodeRange,
        FontFaceDescriptor.FeatureSettings => FeatureSettings,
        FontFaceDescriptor.VariationSettings => VariationSettings,
        FontFaceDescriptor.Display => Display,
        FontFaceDescriptor.AscentOverride => AscentOverride,
        FontFaceDescriptor.DescentOverride => DescentOverride,
        FontFaceDescriptor.LineGapOverride => LineGapOverride,
        _ => throw new ArgumentOutOfRangeException(nameof(descriptor)),
    };
}
