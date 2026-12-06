// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

/// <summary>HTML "navigator compatibility mode", which the user agent string selects.</summary>
public enum NavigatorCompatibility
{
    Unknown = 0,
    Chrome,
    Gecko,
    WebKit,
}

public sealed class WindowNavigator(string userAgent, IReadOnlyList<string> languages, UserActivation userActivation, SessionClipboard clipboard,
    LockManager locks, StorageManager storage)
{
    public string UserAgent { get; } = userAgent;

    public NavigatorCompatibility Compatibility => UserAgent.Contains("Chrome/", StringComparison.Ordinal) ? NavigatorCompatibility.Chrome
        : UserAgent.Contains("AppleWebKit/", StringComparison.Ordinal) ? NavigatorCompatibility.WebKit : NavigatorCompatibility.Gecko;

    public string AppCodeName => "Mozilla";
    public string AppName => "Netscape";
    /// <summary>HTML appVersion: in Chrome and WebKit modes, the user agent string after <c>Mozilla/</c>.</summary>
    public string AppVersion => Compatibility != NavigatorCompatibility.Gecko && UserAgent.StartsWith("Mozilla/", StringComparison.Ordinal)
        ? UserAgent["Mozilla/".Length..]
        : "5.0 (Starling)";
    public string Platform => Environment.OSVersion.Platform.ToString();
    public string Product => "Gecko";

    /// <summary>HTML productSub: "20100101" in Gecko mode, else "20030107".</summary>
    public string ProductSub => Compatibility == NavigatorCompatibility.Gecko ? "20100101" : "20030107";

    /// <summary>HTML vendor: "Google Inc." or "Apple Computer, Inc." when the user agent
    /// string claims that engine, else the empty string.</summary>
    public string Vendor => Compatibility switch
    {
        NavigatorCompatibility.Chrome => "Google Inc.",
        NavigatorCompatibility.WebKit => "Apple Computer, Inc.",
        _ => "",
    };

    public string VendorSub => "";

    /// <summary>Gecko mode only. HTML allows the empty string.</summary>
    public string Oscpu => "";

    /// <summary>Gecko mode only.</summary>
    public bool TaintEnabled() => false;

    /// <summary>The user's preferred languages, most preferred first: the list the
    /// page's HTTP client names in <c>Accept-Language</c>.</summary>
    public IReadOnlyList<string> Languages { get; } = languages.Count > 0 ? languages : throw new ArgumentException("At least one language is required.", nameof(languages));

    public string Language => Languages[0];
    public bool OnLine => true;
    public bool CookieEnabled => true;

    public int HardwareConcurrency => Environment.ProcessorCount;
    public int MaxTouchPoints => 0;
    public bool PdfViewerEnabled => false;

    /// <summary>Empty, because <see cref="PdfViewerEnabled"/> is false (HTML "PDF viewing support").</summary>
    public PluginArray Plugins { get; } = new([]);

    /// <inheritdoc cref="Plugins"/>
    public MimeTypeArray MimeTypes { get; } = new([]);

    public UserActivation UserActivation { get; } = userActivation;

    public WindowClipboard Clipboard { get; } = new(clipboard, userActivation);

    public LockManager Locks { get; } = locks;

    public StorageManager Storage { get; } = storage;

    /// <summary>WebDriver navigator.webdriver: true only under remote control, which Starling does not offer.</summary>
    public bool Webdriver => false;
    public bool JavaEnabled() => false;
}
