// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

public sealed class WindowNavigator(string? userAgent)
{
    public string UserAgent { get; } = userAgent ?? "Mozilla/5.0 (Starling) StarlingBrowser/0.1";
    public string AppCodeName => "Mozilla";
    public string AppName => "Netscape";
    public string Product => "Gecko";
    public string AppVersion => "5.0 (Starling)";
    public string Platform => Environment.OSVersion.Platform.ToString();
    public string Language => "en-US";
    public bool OnLine => true;
    public bool CookieEnabled => true;

    /// <summary>HTML §8.9.1.1: "Google Inc." or "Apple Computer, Inc." when the user agent
    /// string claims that engine, else the empty string.</summary>
    public string Vendor => UserAgent.Contains("Chrome/", StringComparison.Ordinal) ? "Google Inc."
        : UserAgent.Contains("AppleWebKit/", StringComparison.Ordinal) ? "Apple Computer, Inc." : "";

    public int HardwareConcurrency => Environment.ProcessorCount;
    public int MaxTouchPoints => 0;
    public bool PdfViewerEnabled => false;

    /// <summary>WebDriver §4: true only under remote control, which Starling does not offer.</summary>
    public bool Webdriver => false;
    public bool JavaEnabled() => false;
}
