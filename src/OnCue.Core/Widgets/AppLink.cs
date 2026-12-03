namespace OnCue.Core.Widgets;

public enum AppLinkTarget
{
    Today,
    Event,
    Task,
    Alarms,
    AutomaticAlarms,
    QuickCapture,
}

/// <summary>A place in OnCue a widget can open; <see cref="Id"/> for an event or task.</summary>
public sealed record AppLink(AppLinkTarget Target, string? Id = null)
{
    public const string Scheme = "oncue";

    /// <summary>The host of widget links (<c>oncue://auth</c> stays the sign-in return, M15).</summary>
    public const string Host = "open";

    public static readonly string Today = $"{Scheme}://{Host}/today";
    public static readonly string Alarms = $"{Scheme}://{Host}/alarms";
    public static readonly string AutomaticAlarms = $"{Scheme}://{Host}/alarms/automatic";
    public static readonly string QuickCapture = $"{Scheme}://{Host}/plan/add";

    /// <summary><c>oncue://open/event/{id}</c>: event ids hold the calendar id and the UID, so they are URL-encoded.</summary>
    public static string ForEvent(string eventId) => $"{Scheme}://{Host}/event/{Uri.EscapeDataString(eventId)}";

    public static string ForTask(Guid taskId) => $"{Scheme}://{Host}/task/{taskId:N}";

    /// <summary>The in-app route (for the UI): "", "alarms", "alarms/automatic", "plan".</summary>
    public string Route => Target switch
    {
        AppLinkTarget.Alarms => "alarms",
        AppLinkTarget.AutomaticAlarms => "alarms/automatic",
        AppLinkTarget.QuickCapture or AppLinkTarget.Task => "plan",
        _ => "",
    };

    /// <summary>
    /// Only OnCue's own widget routes. Anything else with our scheme and host (an unknown route, a bad id) opens
    /// Today; a different scheme or host (sign-in's <c>oncue://auth</c>, the web) isn't ours: false.
    /// </summary>
    public static bool TryParse(string? text, out AppLink link)
    {
        link = new AppLink(AppLinkTarget.Today);
        if (string.IsNullOrWhiteSpace(text) || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // AbsolutePath keeps the escapes, so an encoded "/" or ":" in an id stays inside its segment.
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        link = parts switch
        {
            ["today"] => new AppLink(AppLinkTarget.Today),
            ["alarms"] => new AppLink(AppLinkTarget.Alarms),
            ["alarms", "automatic"] => new AppLink(AppLinkTarget.AutomaticAlarms),
            ["plan", "add"] => new AppLink(AppLinkTarget.QuickCapture),
            ["task", var id] when Guid.TryParse(id, out var task) => new AppLink(AppLinkTarget.Task, task.ToString("N")),
            ["event", var id] when EventId(id) is { } eventId => new AppLink(AppLinkTarget.Event, eventId),
            _ => new AppLink(AppLinkTarget.Today),
        };
        return true;
    }

    /// <summary>An event id is "{calendar id:N}:{key}"; anything else is refused.</summary>
    private static string? EventId(string segment)
    {
        string id;
        try
        {
            id = Uri.UnescapeDataString(segment);
        }
        catch (UriFormatException)
        {
            return null;
        }

        var colon = id.IndexOf(':');
        return colon == 32 && Guid.TryParseExact(id[..colon], "N", out _) && id.Length > 33 && id.Length <= 2048 ? id : null;
    }
}
