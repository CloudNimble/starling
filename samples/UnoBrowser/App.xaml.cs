// SPDX-License-Identifier: Apache-2.0
namespace Starling.Samples.UnoBrowser;

public sealed partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new Window { Title = "Starling" };
        _window.Content = new MainPage(_window);
#if DEBUG
        // The Uno App MCP did not connect to the app without this call.
        _window.UseStudio();
#endif
        _window.Activate();
    }
}
