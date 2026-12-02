using System.Globalization;
using OnCue.Core.Calendars;

namespace OnCue.UI.Components;

/// <summary>Where an event goes on the day and week timelines, as CSS variables (see .oc-timeline-event).</summary>
internal static class TimelineStyle
{
    /// <summary>Starts within 15 minutes: "next up" counts down and the now-line pulses.</summary>
    public static bool StartsSoon(CalendarEvent e, DateTimeOffset now) =>
        !e.IsAllDay && e.Status != EventStatus.Cancelled && e.Start > now && e.Start - now <= TimeSpan.FromMinutes(15);

    /// <summary>One line of text always fits.</summary>
    public const double MinHeight = 24;

    /// <summary>Too low for a title and a line below it: everything goes on one line.</summary>
    public static bool IsShort(double height) => height < 44;

    public static string Place<T>(LayoutSlot<T> slot, double top, double height) =>
        $"--top: {Px(top)}; --height: {Px(height)}; --left: {Pct(slot.Left)}; --width: {Pct(slot.Width)}; --lines: {Lines(height)}; z-index: {(slot.Cascaded ? Math.Min(slot.Column, 2) + 1 : 1)}";

    public static string Px(double value) => $"{value.ToString("0.#", CultureInfo.InvariantCulture)}px";

    /// <summary>Title lines that fit above the time line (16 px each).</summary>
    private static int Lines(double height) => Math.Max(1, (int)((height - 24) / 16.25));

    private static string Pct(double fraction) => $"{(100 * fraction).ToString("0.###", CultureInfo.InvariantCulture)}%";
}
