using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;
using OnCue.UI.Resources;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;
using OnCue.UI.Services;

namespace OnCue.UI;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared UI and Core services. Each head must also register its platform services:
    /// <c>IHaptics</c>, <c>IPlatformInfo</c>, <c>ISystemChrome</c>, <c>IClipboard</c>, <c>IKeyValueStore</c>,
    /// <c>ISecureStore</c>, <c>ILanguageStore</c>, <c>ICalendarFetcher</c>, <c>INotificationScheduler</c>, <c>IAlarmScheduler</c> and <c>IMotionSensors</c>.
    /// </summary>
    public static IServiceCollection AddOnCueUi(this IServiceCollection services)
    {
        services.AddLocalization();
        services.TryAddSingleton(TimeProvider.System);

        // Core (singletons: shared with background refresh on mobile)
        services.TryAddSingleton<CalendarStore>();
        services.TryAddSingleton<CalendarSyncService>();
        services.TryAddSingleton<CalendarImportService>();
        services.TryAddSingleton<SyncCoordinator>();
        services.TryAddSingleton<IncomingImports>();
        services.TryAddSingleton<OnCue.Core.Calendars.Manual.ManualEventService>();
        services.TryAddSingleton<OnCue.Core.Calendars.Manual.WorkScheduleService>();
        services.TryAddSingleton(sp => new OnCue.Core.Reminders.ReminderService(
            sp.GetRequiredService<CalendarStore>(),
            sp.GetRequiredService<OnCue.Core.Abstractions.INotificationScheduler>(),
            sp.GetRequiredService<IKeyValueStore>(),
            sp.GetRequiredService<TimeProvider>())
        {
            Strings = LocalizedTexts.Reminders(sp.GetRequiredService<IStringLocalizer<Strings>>()),
        });
        services.TryAddSingleton(sp =>
        {
            var L = sp.GetRequiredService<IStringLocalizer<Strings>>();
            return new OnCue.Core.Alarms.AlarmService(
                sp.GetRequiredService<IKeyValueStore>(),
                sp.GetRequiredService<OnCue.Core.Abstractions.IAlarmScheduler>(),
                sp.GetRequiredService<OnCue.Core.Reminders.ReminderService>(),
                sp.GetRequiredService<TimeProvider>())
            {
                Strings = LocalizedTexts.Alarms(L),
            };
        });
        services.TryAddSingleton(sp =>
        {
            var L = sp.GetRequiredService<IStringLocalizer<Strings>>();
            return new OnCue.Core.WakeUp.WakeUpService(
                sp.GetRequiredService<CalendarStore>(),
                sp.GetRequiredService<OnCue.Core.Alarms.AlarmService>(),
                sp.GetRequiredService<OnCue.Core.Abstractions.INotificationScheduler>(),
                sp.GetRequiredService<IKeyValueStore>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<CalendarSyncService>())
            {
                Strings = LocalizedTexts.WakeUp(L),
            };
        });

        // UI
        services.TryAddScoped<UiInterop>();
        services.TryAddScoped<ThemeService>();
        services.TryAddScoped<LanguageService>();
        services.TryAddScoped<ToastService>();
        services.TryAddScoped<EventSheetService>();
        services.TryAddScoped<ShellService>();
        services.TryAddScoped<EventActions>();
        services.TryAddScoped<OnCue.Core.Abstractions.IFileExport, BrowserFileExport>();
        services.TryAddSingleton<BackNavigation>();
        return services;
    }
}
