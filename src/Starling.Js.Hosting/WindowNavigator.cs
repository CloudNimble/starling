// SPDX-License-Identifier: Apache-2.0
namespace Starling.Js.Hosting;

public sealed class WindowNavigator(string? userAgent)
{
    public string UserAgent { get; } = userAgent ?? "Mozilla/5.0 (Starling) StarlingBrowser/0.1";
    public string AppName => "Netscape";
    public string AppVersion => "5.0 (Starling)";
    public string Platform => Environment.OSVersion.Platform.ToString();
    public string Language => "en-US";
    public bool OnLine => true;
    public bool CookieEnabled => true;
    public bool JavaEnabled() => false;
}
