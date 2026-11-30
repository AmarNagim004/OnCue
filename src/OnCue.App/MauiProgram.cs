using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using OnCue.Core.Abstractions;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;
using OnCue.Services;
using OnCue.UI;

namespace OnCue;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.ConfigureLifecycleEvents(events =>
        {
#if IOS
            events.AddiOS(ios => ios
                .FinishedLaunching((_, _) =>
                {
                    IosIntegration.RegisterBackgroundRefresh();
                    return true;
                })
                .DidEnterBackground(_ => IosIntegration.ScheduleBackgroundRefresh())
                .OpenUrl((_, url, _) => IosIntegration.OpenUrl(url)));
#endif
        });

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddOnCueUi();

        // Platform services
        builder.Services.AddSingleton<IPlatformInfo, MauiPlatformInfo>();
        builder.Services.AddSingleton<IHaptics, MauiHaptics>();
        builder.Services.AddSingleton<MauiSystemChrome>();
        builder.Services.AddSingleton<ISystemChrome>(sp => sp.GetRequiredService<MauiSystemChrome>());
        builder.Services.AddSingleton<OnCue.Core.Abstractions.IClipboard, MauiClipboard>();
        builder.Services.AddSingleton<OnCue.Core.Abstractions.IFileExport, MauiFileExport>();
        builder.Services.AddSingleton<IKeyValueStore, SqliteKeyValueStore>();
        builder.Services.AddSingleton<ISecureStore, MauiSecureStore>();
        builder.Services.AddSingleton<ICalendarFetcher>(_ => new HttpCalendarFetcher(new HttpClient()));
        builder.Services.AddSingleton<MainPage>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
