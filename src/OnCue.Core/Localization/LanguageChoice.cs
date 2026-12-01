using System.Globalization;

namespace OnCue.Core.Localization;

/// <summary>The app language the user picked in Settings.</summary>
public enum LanguagePreference
{
    /// <summary>The device language when OnCue has it (English or Dutch), else English.</summary>
    System,
    English,
    Dutch,
}

/// <summary>
/// Turns the language choice into the culture the app runs in (strings, dates, times, first day of the week).
/// The language comes from the choice; the region (date order, 24-hour clock) stays the device's where that
/// combination exists, so "English" on a Dutch phone gives English text with Dutch dates and times.
/// </summary>
public static class LanguageChoice
{
    /// <summary>The languages OnCue has strings for. English is the fallback (the neutral resources).</summary>
    public static readonly IReadOnlyList<string> Supported = ["en", "nl"];

    /// <summary>The stored code: "en", "nl", or null for the device language.</summary>
    public static string? Code(LanguagePreference preference) => preference switch
    {
        LanguagePreference.English => "en",
        LanguagePreference.Dutch => "nl",
        _ => null,
    };

    public static LanguagePreference Parse(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        "en" => LanguagePreference.English,
        "nl" => LanguagePreference.Dutch,
        _ => LanguagePreference.System,
    };

    /// <summary>The language the choice ends up as: "en" or "nl".</summary>
    public static string LanguageOf(LanguagePreference preference, CultureInfo device) =>
        Code(preference) ?? (Supported.Contains(device.TwoLetterISOLanguageName) ? device.TwoLetterISOLanguageName : "en");

    /// <summary>The culture to run in for this choice on a device with the given culture.</summary>
    public static CultureInfo Resolve(LanguagePreference preference, CultureInfo device)
    {
        var language = LanguageOf(preference, device);
        if (device.TwoLetterISOLanguageName == language && !device.IsNeutralCulture)
        {
            return device;
        }

        var region = RegionOf(device);
        return (region is null ? null : TryGet($"{language}-{region}"))
            ?? TryGet(language == "nl" ? "nl-NL" : "en-GB")
            ?? CultureInfo.InvariantCulture;
    }

    /// <summary>Parses a device language tag ("nl-NL", "en_US", "nl"); null or unknown gives null.</summary>
    public static CultureInfo? FromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var name = tag.Trim().Replace('_', '-');
        return TryGet(name) ?? TryGet(name.Split('-')[0]);
    }

    private static string? RegionOf(CultureInfo culture)
    {
        // The last two-letter (or three-digit) subtag: "nl-NL" → NL, "zh-Hans-CN" → CN.
        var parts = culture.Name.Split('-');
        for (var i = parts.Length - 1; i > 0; i--)
        {
            if (parts[i].Length == 2 || (parts[i].Length == 3 && parts[i].All(char.IsDigit)))
            {
                return parts[i].ToUpperInvariant();
            }
        }

        return null;
    }

    private static CultureInfo? TryGet(string name)
    {
        try
        {
            return CultureInfo.GetCultureInfo(name, predefinedOnly: true);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }
}
