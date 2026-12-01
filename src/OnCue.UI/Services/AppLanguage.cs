using System.Globalization;
using OnCue.Core.Localization;

namespace OnCue.UI.Services;

/// <summary>
/// The language the app runs in, for the whole process (UI, notification texts, native code via
/// <c>Strings.Get</c>). Each head calls <see cref="Initialize"/> once at start-up with the saved choice and the
/// device culture; <see cref="LanguageService"/> changes it from Settings.
/// </summary>
public static class AppLanguage
{
    /// <summary>The device's culture at start-up (what "Automatic" follows).</summary>
    public static CultureInfo Device { get; private set; } = CultureInfo.CurrentCulture;

    public static LanguagePreference Preference { get; private set; }

    public static CultureInfo Culture { get; private set; } = CultureInfo.CurrentCulture;

    /// <summary>"en" or "nl": what <c>&lt;html lang&gt;</c> says.</summary>
    public static string Language => LanguageChoice.LanguageOf(Preference, Device);

    public static void Initialize(string? saved, CultureInfo? device)
    {
        Device = device ?? CultureInfo.CurrentCulture;
        Set(LanguageChoice.Parse(saved));
    }

    /// <summary>
    /// Switches the process culture. Only the <c>DefaultThreadCurrent*</c> cultures are set: they apply to every
    /// thread at once. Setting <c>CultureInfo.CurrentCulture</c> would pin a culture on the calling thread's async
    /// flow, which a later change through the defaults could no longer reach.
    /// </summary>
    public static void Set(LanguagePreference preference)
    {
        Preference = preference;
        Culture = LanguageChoice.Resolve(preference, Device);
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
    }
}
