// SPDX-License-Identifier: Apache-2.0
namespace Starling.Samples.MauiBrowser;

internal sealed class App : Application
{
    public App() => UserAppTheme = AppTheme.Dark;

    protected override Window CreateWindow(IActivationState? activationState) => new(new BrowserPage())
    {
        Title = "Starling",
        Width = 1280,
        Height = 860,
        MinimumWidth = 480,
        MinimumHeight = 320,
    };
}
