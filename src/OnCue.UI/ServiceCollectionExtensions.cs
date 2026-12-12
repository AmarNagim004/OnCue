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
    /// <c>IHaptics</c>, <c>IPlatformInfo</c>, <c>ISystemChrome</c>, <c>IClipboard</c>, <c>ILanguageStore</c>,
    /// <c>ICalendarFetcher</c>, <c>INotificationScheduler</c>, <c>IAlarmScheduler</c>, <c>IMotionSensors</c> and
    /// <c>IAccountPlatform</c>, and its stores through <see cref="AddOnCueStorage"/>.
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
        services.TryAddSingleton<AppLinks>();
        services.TryAddSingleton<OnCue.Core.Calendars.Manual.ManualEventService>();
        services.TryAddSingleton<OnCue.Core.Calendars.Manual.WorkScheduleService>();
        services.TryAddSingleton(sp => new OnCue.Core.Reminders.ReminderService(
            sp.GetRequiredService<CalendarStore>(),
            sp.GetRequiredService<OnCue.Core.Abstractions.INotificationScheduler>(),
            sp.GetRequiredService<IKeyValueStore>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<OnCue.Core.Planner.PlannerStore>())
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
        // Where each ring's sound went (M26): written by the phones, shown in Settings → About.
        services.TryAddSingleton(sp => new OnCue.Core.Alarms.RingRouteLogService(
            sp.GetRequiredService<IKeyValueStore>(), sp.GetRequiredService<TimeProvider>()));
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

        // Plan: tasks, projects, notes, routines
        services.TryAddSingleton<OnCue.Core.Planner.PlannerStore>();
        services.TryAddSingleton<OnCue.Core.Planner.PlanRolloverService>();

        // Home-screen widgets (M25): the snapshot the phones' widgets draw. The heads register their IWidgetHost.
        services.TryAddSingleton<OnCue.Core.Abstractions.IWidgetHost, OnCue.Core.Abstractions.NoWidgets>();
        services.TryAddSingleton(sp => new OnCue.Core.Widgets.WidgetService(
            sp.GetRequiredService<CalendarStore>(),
            sp.GetRequiredService<OnCue.Core.Alarms.AlarmService>(),
            sp.GetRequiredService<OnCue.Core.WakeUp.WakeUpService>(),
            sp.GetRequiredService<OnCue.Core.Planner.PlannerStore>(),
            sp.GetRequiredService<OnCue.Core.Abstractions.IWidgetHost>(),
            sp.GetRequiredService<TimeProvider>())
        {
            Texts = LocalizedTexts.Widgets(sp.GetRequiredService<IStringLocalizer<Strings>>()),
            Where = LocalizedTexts.Reminders(sp.GetRequiredService<IStringLocalizer<Strings>>()),
            Culture = System.Globalization.CultureInfo.CurrentCulture,
        });

        // Imported alarm sounds (M27): names in a device-local collection, the MP3s where the head keeps files.
        services.TryAddSingleton<OnCue.Core.Abstractions.ISoundFileStore, OnCue.Core.Abstractions.InMemorySoundFileStore>();
        services.TryAddSingleton(sp => new OnCue.Core.Alarms.SoundLibrary(
            sp.GetRequiredService<IKeyValueStore>(),
            sp.GetRequiredService<OnCue.Core.Abstractions.ISoundFileStore>(),
            sp.GetRequiredService<TimeProvider>()));

        // Accounts and sync (M15). Link imports (M27) may take minutes: they get their own client.
        services.TryAddSingleton(_ => new OnCue.Core.Accounts.AccountApi(
            new HttpClient { Timeout = TimeSpan.FromSeconds(60) },
            new HttpClient { Timeout = TimeSpan.FromMinutes(5) }));
        services.TryAddSingleton<OnCue.Core.Accounts.AccountService>();

        // UI
        services.TryAddScoped<UiInterop>();
        services.TryAddScoped<ThemeService>();
        services.TryAddScoped<LanguageService>();
        services.TryAddScoped<ToastService>();
        services.TryAddScoped<EventSheetService>();
        services.TryAddScoped<PlanSheetService>();
        services.TryAddScoped<PlanFilterState>();
        services.TryAddScoped<CalendarViewState>();
        services.TryAddScoped<StopAnimationService>();
        services.TryAddScoped<AlarmAccessPrompt>();
        services.TryAddScoped<SoundImporter>();
        services.TryAddScoped<ShellService>();
        services.TryAddScoped<EventActions>();
        services.TryAddScoped<OnCue.Core.Abstractions.IFileExport, BrowserFileExport>();
        services.TryAddSingleton<BackNavigation>();
        return services;
    }

    /// <summary>
    /// The platform's document and secret stores, wrapped so changes follow the account (DECISIONS §23). Everything
    /// resolves <c>IKeyValueStore</c> / <c>ISecureStore</c> to the wrappers; the account service reaches the platform
    /// stores underneath for its own bookkeeping.
    /// </summary>
    public static IServiceCollection AddOnCueStorage(this IServiceCollection services,
        Func<IServiceProvider, IKeyValueStore> documents, Func<IServiceProvider, ISecureStore> secrets)
    {
        services.AddSingleton(sp => new OnCue.Core.Accounts.SyncingKeyValueStore(documents(sp), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IKeyValueStore>(sp => sp.GetRequiredService<OnCue.Core.Accounts.SyncingKeyValueStore>());
        services.AddSingleton(sp => new OnCue.Core.Accounts.SyncingSecureStore(secrets(sp), sp.GetRequiredService<OnCue.Core.Accounts.SyncingKeyValueStore>()));
        services.AddSingleton<ISecureStore>(sp => sp.GetRequiredService<OnCue.Core.Accounts.SyncingSecureStore>());
        return services;
    }
}
