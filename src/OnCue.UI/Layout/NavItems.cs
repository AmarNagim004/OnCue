using Microsoft.AspNetCore.Components.Routing;

namespace OnCue.UI.Layout;

internal sealed record NavItem(string Href, string Icon, string LabelKey, NavLinkMatch Match = NavLinkMatch.Prefix);

/// <summary>Top-level destinations, shared by the phone tab bar and the desktop sidebar.</summary>
internal static class NavItems
{
    public static readonly IReadOnlyList<NavItem> All =
    [
        new("", "today", "Nav_Today", NavLinkMatch.All),
        new("calendar", "calendar", "Nav_Calendar"),
        new("plan", "list-checks", "Nav_Plan"),
        new("alarms", "alarm", "Nav_Alarms"),
        new("settings", "settings", "Nav_Settings"),
    ];

    /// <summary>Pages that use the extra width of the desktop layout (two columns, the week view).</summary>
    public static bool IsWidePage(string relativePath)
    {
        var path = relativePath.Split('?', '#')[0].Trim('/');
        return path is "" or "calendar" or "plan";
    }

    /// <summary>Pages where the "new event" floating button makes sense.</summary>
    public static bool ShowsFab(string relativePath)
    {
        var path = relativePath.Split('?', '#')[0].Trim('/');
        return path is "" or "calendar";
    }
}
