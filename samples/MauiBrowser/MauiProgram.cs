// SPDX-License-Identifier: Apache-2.0
using Microsoft.Maui.Handlers;

namespace Starling.Samples.MauiBrowser;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Geist-Variable.ttf", Theme.Sans);
                fonts.AddFont("GeistMono-Variable.ttf", Theme.Mono);
            })
            .ConfigureMauiHandlers(handlers => handlers.AddHandler<PageView, PageViewHandler>());

        // The address bar draws its own well, so the native field gets no border or focus ring.
        EntryHandler.Mapper.AppendToMapping("Borderless", (handler, _) =>
        {
            handler.PlatformView.BorderStyle = UIKit.UITextBorderStyle.None;
            handler.PlatformView.FocusEffect = null;
        });

        return builder.Build();
    }
}
