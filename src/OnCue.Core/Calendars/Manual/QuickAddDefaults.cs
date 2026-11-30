namespace OnCue.Core.Calendars.Manual;

/// <summary>
/// Smart defaults for a new event: the next half hour today; late in the evening (from 21:00) it's more
/// likely to be about tomorrow, so 09:00 tomorrow.
/// </summary>
public static class QuickAddDefaults
{
    public static readonly TimeOnly LateEvening = new(21, 0);
    public static readonly TimeOnly MorningStart = new(9, 0);

    public static (DateOnly Date, TimeOnly Start) For(DateTime localNow)
    {
        var today = DateOnly.FromDateTime(localNow);
        var now = TimeOnly.FromDateTime(localNow);
        if (now >= LateEvening)
        {
            return (today.AddDays(1), MorningStart);
        }

        var minutes = now.Hour * 60 + now.Minute;
        var next = (minutes / 30 + 1) * 30; // strictly after now: 10:00 → 10:30, 10:29 → 10:30
        return (today, new TimeOnly(next / 60, next % 60));
    }
}
