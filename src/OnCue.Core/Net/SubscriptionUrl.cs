using System.Text.RegularExpressions;

namespace OnCue.Core.Net;

public enum UrlProblem
{
    None,
    Empty,
    NotAUrl,
    UnsupportedScheme,
    UnsupportedPort,
    HasCredentials,
    NotHrLink,
}

/// <summary>Normalises and validates calendar subscription links (https / http / webcal).</summary>
public static partial class SubscriptionUrl
{
    /// <summary>webcal:// and webcals:// become https://; whitespace and stray quotes/angle brackets are stripped.</summary>
    public static UrlProblem TryNormalize(string? input, out Uri? uri)
    {
        uri = null;
        var text = input?.Trim().Trim('"', '\'', '<', '>').Trim();
        if (string.IsNullOrEmpty(text))
        {
            return UrlProblem.Empty;
        }

        if (text.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
        {
            text = "https://" + text["webcal://".Length..];
        }
        else if (text.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase))
        {
            text = "https://" + text["webcals://".Length..];
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var parsed))
        {
            return UrlProblem.NotAUrl;
        }

        if (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
        {
            return UrlProblem.UnsupportedScheme;
        }

        if (string.IsNullOrEmpty(parsed.Host))
        {
            return UrlProblem.NotAUrl;
        }

        if (!parsed.IsDefaultPort && parsed.Port is not (80 or 443))
        {
            return UrlProblem.UnsupportedPort;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            return UrlProblem.HasCredentials;
        }

        uri = parsed;
        return UrlProblem.None;
    }

    // ---- Hogeschool Rotterdam preset ----

    public const string HrHost = "mobile-web.hr.nl";

    public const string HrManualUrl = "https://hint.hr.nl/nl/HR/english/services/ict/it-manuals/add-schedule-to-your-calendar/";

    [GeneratedRegex(@"^https://mobile-web\.hr\.nl/icalendar/calendar\.ics\?token=[^\s&#]+$", RegexOptions.IgnoreCase)]
    private static partial Regex HrPattern();

    /// <summary>Validates the personal HR timetable link (https://mobile-web.hr.nl/icalendar/calendar.ics?token=…).</summary>
    public static UrlProblem ValidateHr(string? input, out Uri? uri)
    {
        var problem = TryNormalize(input, out uri);
        if (problem != UrlProblem.None)
        {
            return problem;
        }

        if (!HrPattern().IsMatch(uri!.AbsoluteUri))
        {
            uri = null;
            return UrlProblem.NotHrLink;
        }

        return UrlProblem.None;
    }

    /// <summary>True when the clipboard text is worth offering as "Paste link".</summary>
    public static bool LooksLikeCalendarLink(string? text) =>
        TryNormalize(text, out var uri) == UrlProblem.None &&
        (uri!.AbsolutePath.EndsWith(".ics", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals(HrHost, StringComparison.OrdinalIgnoreCase) ||
         uri.AbsolutePath.Contains("ical", StringComparison.OrdinalIgnoreCase) ||
         text!.TrimStart().StartsWith("webcal", StringComparison.OrdinalIgnoreCase));
}
