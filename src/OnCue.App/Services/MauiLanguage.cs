using System.Globalization;
using OnCue.Core.Abstractions;
using OnCue.Core.Localization;
using OnCue.UI.Resources;

namespace OnCue.Services;

/// <summary>
/// The language choice in MAUI Preferences, so it is there before DI and the WebView exist (background alarm
/// and notification code runs without the UI).
/// </summary>
internal sealed class MauiLanguageStore : ILanguageStore
{
    private const string Key = "language";

    public static string? Load() => Preferences.Default.Get<string?>(Key, null);

    public string? Saved => Load();

    public void Save(string? code)
    {
        if (code is null)
        {
            Preferences.Default.Remove(Key);
        }
        else
        {
            Preferences.Default.Set(Key, code);
        }
    }

    public void RefreshNativeTexts()
    {
#if ANDROID
        // Android keeps channel names on its side; renaming a channel with the same id is allowed.
        var context = Android.App.Application.Context;
        AlarmRingService.EnsureChannel(context);
        var manager = (Android.App.NotificationManager)context.GetSystemService(Android.Content.Context.NotificationService)!;
        Rename(manager, MauiNotificationScheduler.ReminderChannel, "Channel_Reminders", "Channel_RemindersHint");
        Rename(manager, MauiNotificationScheduler.QuietChannel, "Channel_Quiet", "Channel_QuietHint");
#endif
    }

#if ANDROID
    private static void Rename(Android.App.NotificationManager manager, string id, string name, string hint)
    {
        if (manager.GetNotificationChannel(id) is not { } channel)
        {
            return;
        }

        channel.Name = Strings.Get(name);
        channel.Description = Strings.Get(hint);
        manager.CreateNotificationChannel(channel);
    }
#endif

    /// <summary>
    /// The device language as the OS reports it for this app. Android 13+ and iOS both let people pick a
    /// language per app in system settings; that choice is what these return.
    /// </summary>
    public static CultureInfo? DeviceCulture()
    {
        try
        {
#if ANDROID
            var locales = Android.App.Application.Context.Resources?.Configuration?.Locales;
            return locales is { IsEmpty: false } ? LanguageChoice.FromTag(locales.Get(0)?.ToLanguageTag()) : null;
#elif IOS
            // The best of the app's localizations (en, nl; CFBundleLocalizations) for the user's language list,
            // with the region from the device's locale.
            var language = Foundation.NSBundle.MainBundle.PreferredLocalizations.FirstOrDefault();
            var region = Foundation.NSLocale.CurrentLocale.CountryCode;
            return LanguageChoice.FromTag(language is null ? null : region is null ? language : $"{language}-{region}");
#else
            return null;
#endif
        }
        catch (Exception)
        {
            return null;
        }
    }
}
