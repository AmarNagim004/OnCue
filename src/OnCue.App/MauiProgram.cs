using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using OnCue.Core.Abstractions;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;
using OnCue.Services;
using OnCue.UI;
using Plugin.LocalNotification;
using Plugin.LocalNotification.EventArgs;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace OnCue;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // First: everything below (notification categories, channels, Core service texts) reads strings.
        OnCue.UI.Services.AppLanguage.Initialize(MauiLanguageStore.Load(), MauiLanguageStore.DeviceCulture());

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
                .OpenUrl((_, url, _) => IosIntegration.OpenUrl(url))
                // Scene lifecycle (iOS 27 SDK): backgrounding and URLs arrive per scene instead.
                .SceneDidEnterBackground(_ => IosIntegration.ScheduleBackgroundRefresh())
                .SceneOpenUrl((_, contexts) => IosIntegration.OpenUrls(contexts))
                .SceneWillConnect((_, _, options) => IosIntegration.OpenUrls(options.UrlContexts)));
#endif
        });

        // Reminder notifications: category actions (Snooze, Got it, Open) and Android channels.
        builder.UseLocalNotification(MauiNotificationScheduler.Configure);

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddOnCueUi();

        // Platform services
        builder.Services.AddSingleton<IPlatformInfo, MauiPlatformInfo>();
        builder.Services.AddSingleton<IHaptics, MauiHaptics>();
        builder.Services.AddSingleton<MauiSystemChrome>();
        builder.Services.AddSingleton<ISystemChrome>(sp => sp.GetRequiredService<MauiSystemChrome>());
        builder.Services.AddSingleton<OnCue.Core.Abstractions.IClipboard, MauiClipboard>();
        builder.Services.AddSingleton<OnCue.Core.Abstractions.IFileExport, MauiFileExport>();
        builder.Services.AddSingleton<SqliteKeyValueStore>();
        builder.Services.AddSingleton<MauiSecureStore>();
        builder.Services.AddOnCueStorage(sp => sp.GetRequiredService<SqliteKeyValueStore>(), sp => sp.GetRequiredService<MauiSecureStore>());
        builder.Services.AddSingleton<IAccountPlatform, MauiAccountPlatform>();
        builder.Services.AddSingleton<ILanguageStore, MauiLanguageStore>();
        builder.Services.AddSingleton<INotificationScheduler, MauiNotificationScheduler>();
        builder.Services.AddSingleton<ISoundFileStore, MauiSoundFileStore>();
#if ANDROID
        builder.Services.AddSingleton<IAlarmScheduler, AndroidAlarmScheduler>();
        builder.Services.AddSingleton<IWidgetHost, OnCue.Widgets.AndroidWidgetHost>();
#elif IOS
        builder.Services.AddSingleton<IAlarmScheduler, IosAlarmScheduler>();
        builder.Services.AddSingleton<IWidgetHost, IosWidgetHost>();
#endif
        builder.Services.AddSingleton<IMotionSensors, MauiMotionSensors>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Transient<IMauiInitializeService, NotificationBridge>());
        builder.Services.AddSingleton<ICalendarFetcher>(_ => new HttpCalendarFetcher(new HttpClient()));
        builder.Services.AddSingleton<MainPage>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}

/// <summary>
/// Subscribes to notification taps while the app is being built, so actions tapped while the app wasn't running
/// (Android starts the process for the action receiver) still reach the reminder service.
/// </summary>
internal sealed class NotificationBridge : IMauiInitializeService
{
    public void Initialize(IServiceProvider services)
    {
        LocalNotificationCenter.Current.NotificationActionTapped += e =>
        {
            if (TryConfirmAwake(services, e))
            {
                return;
            }

            if (!TryRing(services, e.Request?.ReturningData))
            {
                MauiNotificationScheduler.OnActionTapped(services, e);
            }
        };
        // iOS: an alarm notification arriving while the app is open rings in the app straight away.
        LocalNotificationCenter.Current.NotificationReceived += e => TryRing(services, e.Request?.ReturningData);
    }

    /// <summary>
    /// iOS wake-up checks carry <c>wakecheck:{id}</c> (M28): "I'm awake" answers it; tapping the notification just opens
    /// OnCue, which asks again in the app.
    /// </summary>
    private static bool TryConfirmAwake(IServiceProvider services, NotificationActionEventArgs e)
    {
        if (e.Request?.ReturningData is not { } data || !data.StartsWith("wakecheck:", StringComparison.Ordinal))
        {
            return false;
        }

        if (e.ActionId == MauiNotificationScheduler.ActionAwake && Guid.TryParse(data[10..], out var id)
            && services.GetService<OnCue.Core.Alarms.AlarmService>() is { } alarms)
        {
            _ = alarms.ConfirmAwakeAsync(id);
        }

        return true;
    }

    /// <summary>iOS alarm chain notifications carry <c>alarm:{id}</c>: tapping one (or receiving it in the app) rings.</summary>
    private static bool TryRing(IServiceProvider services, string? data)
    {
        if (data is null || !data.StartsWith("alarm:", StringComparison.Ordinal) || !Guid.TryParse(data[6..], out var id))
        {
            return false;
        }

        if (services.GetService<OnCue.Core.Alarms.AlarmService>() is { } alarms)
        {
            _ = alarms.OnRingAsync(id);
        }

        return true;
    }
}
