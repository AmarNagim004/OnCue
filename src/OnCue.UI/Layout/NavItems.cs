using Microsoft.AspNetCore.Components.Routing;

namespace OnCue.UI.Layout;

internal sealed record NavItem(string Href, string Icon, string AnimatedIcon, string LabelKey, NavLinkMatch Match = NavLinkMatch.Prefix);

/// <summary>Top-level destinations, shared by the phone tab bar and the desktop sidebar.</summary>
internal static class NavItems
{
    public static readonly IReadOnlyList<NavItem> All =
    [
        new("", "today", "tab-today", "Nav_Today", NavLinkMatch.All),
        new("calendar", "calendar", "tab-calendar", "Nav_Calendar"),
        new("plan", "plan", "tab-plan", "Nav_Plan"),
        new("alarms", "alarm", "tab-alarms", "Nav_Alarms"),
        new("settings", "settings", "tab-settings", "Nav_Settings"),
    ];

    /// <summary>
    /// How much of the desktop's width a page uses: <c>is-full</c> (the week view, a project's board),
    /// <c>is-wide</c> (two columns) or the normal reading width.
    /// </summary>
    public static string? WidthClass(string relativePath)
    {
        var path = relativePath.Split('?', '#')[0].Trim('/');
        return path switch
        {
            "calendar" => "is-full",
            _ when path.StartsWith("plan/projects/", StringComparison.Ordinal) => "is-full",
            "" or "plan" => "is-wide",
            _ => null,
        };
    }

    /// <summary>Pages where the "new event" floating button makes sense.</summary>
    public static bool ShowsFab(string relativePath)
    {
        var path = relativePath.Split('?', '#')[0].Trim('/');
        return path is "" or "calendar";
    }
}
