using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    /// <c>ISecureStore</c> and <c>ICalendarFetcher</c>.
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

        // UI
        services.TryAddScoped<UiInterop>();
        services.TryAddScoped<ThemeService>();
        services.TryAddScoped<ToastService>();
        services.TryAddScoped<EventSheetService>();
        services.TryAddScoped<EventActions>();
        services.TryAddScoped<OnCue.Core.Abstractions.IFileExport, BrowserFileExport>();
        services.TryAddSingleton<BackNavigation>();
        return services;
    }
}
