using System.Globalization;
using Microsoft.AspNetCore.Components;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Localization;
using OnCue.Core.Reminders;

namespace OnCue.UI.Services;

/// <summary>
/// The language choice in Settings. A change switches the process culture, gives the Core services their texts
/// in the new language, re-schedules reminders and alarms (their texts are baked into scheduled notifications),
/// and reloads the UI so every page renders again. On the web the reload restarts the app, which applies the
/// saved choice at start-up.
/// </summary>
public sealed class LanguageService(
    ILanguageStore store,
    IServiceProvider services,
    ReminderService reminders,
    AlarmService alarms,
    NavigationManager nav,
    UiInterop ui)
{
    public LanguagePreference Preference => AppLanguage.Preference;

    /// <summary>The language "Automatic" picks on this device: "en" or "nl".</summary>
    public static string DeviceLanguage => LanguageChoice.LanguageOf(LanguagePreference.System, AppLanguage.Device);

    /// <summary>Tells the page its language (<c>&lt;html lang&gt;</c>, for screen readers and hyphenation).</summary>
    public ValueTask InitializeAsync() => ui.InvokeVoidAsync("setLanguage", AppLanguage.Language);

    public async Task SetAsync(LanguagePreference preference)
    {
        if (preference == AppLanguage.Preference)
        {
            return;
        }

        store.Save(LanguageChoice.Code(preference));
        AppLanguage.Set(preference);
        // This async flow may carry a culture of its own; use the new one for the rest of it too.
        CultureInfo.CurrentCulture = AppLanguage.Culture;
        CultureInfo.CurrentUICulture = AppLanguage.Culture;

        LocalizedTexts.ApplyTo(services);
        store.RefreshNativeTexts();
        try
        {
            await reminders.RescheduleAsync();
            await alarms.RearmAsync();
        }
        catch (Exception)
        {
            // Scheduling problems surface on their own pages; the language change itself must still go through.
        }

        nav.NavigateTo(nav.Uri, forceLoad: true);
    }
}
