namespace OnCue.Core.Time;

/// <summary>
/// Splits a remaining duration into the two most significant units for display
/// ("7 h 33 min", "2 d 4 h", "45 s"). Minutes round <em>up</em>, like system alarm clocks:
/// an alarm 7 h 32 min 10 s away reads "7 h 33 min".
/// </summary>
public readonly record struct CountdownParts(int Days, int Hours, int Minutes, int Seconds)
{
    public bool IsPast { get; init; }

    public static CountdownParts From(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return new CountdownParts(0, 0, 0, 0) { IsPast = true };
        }

        if (remaining < TimeSpan.FromMinutes(1))
        {
            return new CountdownParts(0, 0, 0, (int)Math.Ceiling(remaining.TotalSeconds));
        }

        var totalMinutes = (long)Math.Ceiling(remaining.TotalMinutes);
        var days = (int)(totalMinutes / (24 * 60));
        var hours = (int)(totalMinutes / 60 % 24);
        var minutes = (int)(totalMinutes % 60);

        // Two most significant units only.
        return days > 0
            ? new CountdownParts(days, hours, 0, 0)
            : new CountdownParts(0, hours, minutes, 0);
    }

    /// <summary>How often the display should refresh to stay accurate.</summary>
    public static TimeSpan RefreshInterval(TimeSpan remaining) =>
        remaining < TimeSpan.FromMinutes(1) ? TimeSpan.FromSeconds(1)
        : remaining < TimeSpan.FromHours(1) ? TimeSpan.FromSeconds(5)
        : TimeSpan.FromSeconds(30);
}
