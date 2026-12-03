using System.Globalization;

namespace OnCue.Core.Time;

/// <summary>Short day names shared by the UI and the home-screen widgets (one rule, in Core).</summary>
public static class DayLabel
{
    /// <summary>When an alarm rings, short: "Today", "Tomorrow", the weekday within six days ("Tuesday"), else "Tue 15 Dec".</summary>
    public static string AlarmDay(DateOnly date, DateOnly today, string todayWord, string tomorrowWord, CultureInfo culture)
    {
        if (date == today) return todayWord;
        if (date == today.AddDays(1)) return tomorrowWord;
        if (date > today && date <= today.AddDays(6)) return Capitalize(date.ToString("dddd", culture), culture);
        return Capitalize(date.ToString("ddd d MMM", culture), culture);
    }

    public static string Capitalize(string s, CultureInfo culture) =>
        s.Length == 0 ? s : char.ToUpper(s[0], culture) + s[1..];
}
