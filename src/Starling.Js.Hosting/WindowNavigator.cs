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

public sealed class WindowNavigator(string? userAgent, UserActivation userActivation, SessionClipboard clipboard, LockManager locks,
    StorageManager storage)
{
    public string UserAgent { get; } = userAgent ?? "Mozilla/5.0 (Starling) StarlingBrowser/0.1";

    public NavigatorCompatibility Compatibility => UserAgent.Contains("Chrome/", StringComparison.Ordinal) ? NavigatorCompatibility.Chrome
        : UserAgent.Contains("AppleWebKit/", StringComparison.Ordinal) ? NavigatorCompatibility.WebKit : NavigatorCompatibility.Gecko;

    public string AppCodeName => "Mozilla";
    public string AppName => "Netscape";
    public string AppVersion => "5.0 (Starling)";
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

    public string Language => "en-US";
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
