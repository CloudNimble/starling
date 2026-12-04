// SPDX-License-Identifier: Apache-2.0
using Uno.UI.Hosting;

namespace Starling.Samples.UnoBrowser;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        var host = UnoPlatformHostBuilder.Create()
            .App(() => new App())
            .UseX11()
            .UseLinuxFrameBuffer()
            .UseMacOS()
            .UseWin32()
            .Build();

        host.Run();
    }
}
