using System.Security.Cryptography;
using System.Text;

namespace OnCue.Core.Calendars.Manual;

/// <summary>One working day of a <see cref="WorkSchedule"/>: every week on <see cref="Day"/>, from start to end.</summary>
public sealed record WorkShift
{
    public required DayOfWeek Day { get; init; }

    public required TimeOnly Start { get; init; }

    /// <summary>End time. At or before <see cref="Start"/> means the shift ends the next day (a night shift).</summary>
    public required TimeOnly End { get; init; }

    public bool EndsNextDay => End <= Start;

    /// <summary>TimeOnly subtraction wraps past midnight (06:00 − 22:00 = 8 h); equal times are a full day.</summary>
    public TimeSpan Length => End == Start ? TimeSpan.FromDays(1) : End - Start;
}

/// <summary>
/// A work schedule calendar: the same hours every week, per weekday. Its id is the id of its
/// <see cref="CalendarSource"/> (kind <see cref="SourceKind.WorkSchedule"/>), whose name is the shifts' title.
/// Occurrences go through the manual-event pipeline (one weekly series per day, DECISIONS §18). Whether a day may
/// trigger wake-up alarms is that day's series overlay ("Don't wake me for this series"), so the schedule editor and
/// the event sheet show the same switch.
/// </summary>
public sealed record WorkSchedule
{
    public required Guid Id { get; init; }

    /// <summary>Optional place or address, the location of every shift.</summary>
    public string? Place { get; init; }

    /// <summary>IANA time zone of the wall-clock times.</summary>
    public required string TimeZoneId { get; init; }

    /// <summary>The first day with shifts (the day the schedule was made, so no made-up history).</summary>
    public required DateOnly StartsOn { get; init; }

    public IReadOnlyList<WorkShift> Shifts { get; init; } = [];

    /// <summary>Single dates without a shift ("Day off" on an occurrence).</summary>
    public IReadOnlyList<DateOnly> DaysOff { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public WorkShift? ShiftOn(DayOfWeek day) => Shifts.FirstOrDefault(s => s.Day == day);

    /// <summary>Stable id of the weekly series for <paramref name="day"/> (its UID), so notes and wake-up settings stay put when the hours change.</summary>
    public static Guid SeriesId(Guid scheduleId, DayOfWeek day)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"oncue-shift|{scheduleId:N}|{(int)day}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>The <see cref="CalendarEvent.SeriesKey"/> of a day's shifts.</summary>
    public static string SeriesKey(Guid scheduleId, DayOfWeek day) =>
        Import.EventKeys.SeriesFromUid(SeriesId(scheduleId, day).ToString("N"));

    /// <summary>
    /// The schedule as manual-event definitions: one weekly event per working day, starting on the first such day on
    /// or after <see cref="StartsOn"/>. Days off become skipped dates of their day's series.
    /// </summary>
    public IReadOnlyList<ManualEvent> ToManualEvents(string title) => Shifts
        .GroupBy(s => s.Day)
        .Select(g => g.First())
        .OrderBy(s => ((int)s.Day + 6) % 7)
        .Select(shift =>
        {
            var first = StartsOn.AddDays(((int)shift.Day - (int)StartsOn.DayOfWeek + 7) % 7);
            var start = first.ToDateTime(shift.Start);
            return new ManualEvent
            {
                Id = SeriesId(Id, shift.Day),
                Title = title,
                LocalStart = start,
                LocalEnd = start + shift.Length,
                TimeZoneId = TimeZoneId,
                Place = string.IsNullOrWhiteSpace(Place) ? null : Place.Trim(),
                Repeat = new RepeatRule { Frequency = RepeatFrequency.Weekly, Days = [shift.Day] },
                SkippedDates = [.. DaysOff.Where(d => d.DayOfWeek == shift.Day && d >= first).Order()],
                CreatedAt = CreatedAt,
                UpdatedAt = UpdatedAt,
            };
        })
        .ToList();
}
