using System.Security.Cryptography;
using System.Text.Json.Serialization;
using OnCue.Core.Notes;
using OnCue.Core.Reminders;

namespace OnCue.Core.Planner;

public enum ReminderUnit
{
    Minutes,
    Hours,
    Days,
    Weeks,
    Months,
}

public enum ReminderFrequency
{
    Never,
    Hourly,
    Daily,
    Weekly,
    Monthly,
    Yearly,
}

/// <summary>What "the second …" counts: a weekday, any day, a working day or a day of the weekend.</summary>
public enum OrdinalDay
{
    Day,
    Weekday,
    WeekendDay,
    Monday,
    Tuesday,
    Wednesday,
    Thursday,
    Friday,
    Saturday,
    Sunday,
}

/// <summary>How a task's reminder repeats. Wall-clock: a 09:00 reminder stays at 09:00 across a clock change.</summary>
/// <remarks>Source-generated JSON sets missing properties to their default, so every default means "not set".</remarks>
public sealed record ReminderRepeat
{
    public ReminderFrequency Frequency { get; init; }

    /// <summary>Every N hours / days / weeks / months / years. Below 1 counts as 1 (<see cref="Every"/>).</summary>
    public int Interval { get; init; }

    /// <summary>Weekly: which weekdays; empty: the first reminder's.</summary>
    public IReadOnlyList<DayOfWeek> Days
    {
        get => _days ?? [];
        init => _days = value;
    }

    private readonly IReadOnlyList<DayOfWeek>? _days;

    /// <summary>Monthly and yearly: days of the month (a day a month doesn't have is its last day); empty: the first reminder's.</summary>
    public IReadOnlyList<int> MonthDays
    {
        get => _monthDays ?? [];
        init => _monthDays = value;
    }

    private readonly IReadOnlyList<int>? _monthDays;

    /// <summary>Monthly and yearly: 1–5 or -1 (last) picks "the second Tuesday" over <see cref="MonthDays"/>; 0: off.</summary>
    public int Ordinal { get; init; }

    public OrdinalDay OrdinalDay { get; init; }

    /// <summary>Yearly: which months (1–12); empty: the first reminder's.</summary>
    public IReadOnlyList<int> Months
    {
        get => _months ?? [];
        init => _months = value;
    }

    private readonly IReadOnlyList<int>? _months;

    /// <summary>The last day it repeats on (inclusive); null: forever.</summary>
    public DateOnly? Until { get; init; }

    [JsonIgnore]
    public int Every => Math.Max(1, Interval);
}

/// <summary>
/// A task's reminder: a day, optionally a time (without one it comes at <see cref="AllDayTime"/>), an earlier
/// heads-up and a repeat. Times are local wall-clock times.
/// </summary>
public sealed record TaskReminder
{
    /// <summary>When a reminder without a time comes (the same moment all-day events use).</summary>
    public static readonly TimeOnly AllDayTime = ReminderPlanner.AllDayAnchor;

    /// <summary>Notification targets that are tasks start with this (event ids start with a calendar's id).</summary>
    private const string TargetPrefix = "task:";

    public DateOnly Date { get; init; }

    public TimeOnly? Time { get; init; }

    /// <summary>An extra reminder this long before; 0: none.</summary>
    public int EarlyAmount { get; init; }

    public ReminderUnit EarlyUnit { get; init; }

    public ReminderRepeat? Repeat { get; init; }

    [JsonIgnore]
    public bool Repeats => Repeat is { Frequency: not ReminderFrequency.Never };

    /// <summary>The first moment it goes off (local).</summary>
    [JsonIgnore]
    public DateTime Start => Date.ToDateTime(Time ?? AllDayTime);

    /// <summary>The early reminder's moment for an occurrence; null: there is none.</summary>
    public DateTime? EarlyFor(DateTime occurrence) => EarlyAmount <= 0 ? null : EarlyUnit switch
    {
        ReminderUnit.Minutes => occurrence.AddMinutes(-EarlyAmount),
        ReminderUnit.Hours => occurrence.AddHours(-EarlyAmount),
        ReminderUnit.Days => occurrence.AddDays(-EarlyAmount),
        ReminderUnit.Weeks => occurrence.AddDays(-7 * EarlyAmount),
        _ => occurrence.AddMonths(-EarlyAmount),
    };

    /// <summary>The moments it goes off (local), in order, from <paramref name="from"/> on. Endless for an endless repeat: take what you need.</summary>
    public IEnumerable<DateTime> Occurrences(DateTime from)
    {
        var start = Start;
        if (start >= from)
        {
            yield return start;
        }

        if (!Repeats)
        {
            yield break;
        }

        var last = start.Year + 200;
        foreach (var at in Raw(start, Repeat!, from))
        {
            if (at.Year > last || (Repeat!.Until is { } until && DateOnly.FromDateTime(at) > until))
            {
                yield break;
            }

            if (at > start && at >= from)
            {
                yield return at;
            }
        }
    }

    /// <summary>The first moment after <paramref name="after"/>; null: it's over.</summary>
    public DateTime? NextAfter(DateTime after)
    {
        foreach (var at in Occurrences(after))
        {
            if (at > after)
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>The same reminder starting at a later occurrence. Keeps "the 31st" when the month it lands in is shorter.</summary>
    public TaskReminder StartingAt(DateTime occurrence) => this with
    {
        Date = DateOnly.FromDateTime(occurrence),
        Time = Time is null && Repeat?.Frequency != ReminderFrequency.Hourly ? null : TimeOnly.FromDateTime(occurrence),
        Repeat = Repeat is { Frequency: ReminderFrequency.Monthly or ReminderFrequency.Yearly, Ordinal: 0, MonthDays.Count: 0 } r
            ? r with { MonthDays = [Date.Day] }
            : Repeat,
    };

    public static string TargetFor(Guid taskId) => $"{TargetPrefix}{taskId:N}";

    /// <summary>The task a notification is about; false when it's about an event.</summary>
    public static bool TryParseTarget(string? target, out Guid taskId)
    {
        taskId = default;
        return target?.StartsWith(TargetPrefix, StringComparison.Ordinal) == true && Guid.TryParse(target.AsSpan(TargetPrefix.Length), out taskId);
    }

    private static IEnumerable<DateTime> Raw(DateTime start, ReminderRepeat r, DateTime from)
    {
        var n = r.Every;
        var since = from > start ? from - start : TimeSpan.Zero;
        var time = TimeOnly.FromDateTime(start);
        switch (r.Frequency)
        {
            case ReminderFrequency.Hourly:
                for (var at = start.AddHours((long)(since.TotalHours / n) * n); ; at = at.AddHours(n))
                {
                    yield return at;
                }

            case ReminderFrequency.Daily:
                for (var at = start.AddDays((long)(since.TotalDays / n) * n); ; at = at.AddDays(n))
                {
                    yield return at;
                }

            case ReminderFrequency.Weekly:
                var offsets = (r.Days.Count > 0 ? r.Days : [start.DayOfWeek]).Select(FromMonday).Distinct().Order().ToList();
                var week = start.Date.AddDays(-FromMonday(start.DayOfWeek));
                for (week = week.AddDays((long)(since.TotalDays / 7 / n) * n * 7); ; week = week.AddDays(7 * n))
                {
                    foreach (var offset in offsets)
                    {
                        yield return week.AddDays(offset) + time.ToTimeSpan();
                    }
                }

            case ReminderFrequency.Monthly:
                // Months are at most 31 days, so this never jumps past `from`.
                for (var m = new DateOnly(start.Year, start.Month, 1).AddMonths((int)(since.TotalDays / 31 / n) * n); ; m = m.AddMonths(n))
                {
                    foreach (var day in DaysIn(m, r, start.Day))
                    {
                        yield return m.AddDays(day - 1).ToDateTime(time);
                    }
                }

            case ReminderFrequency.Yearly:
                var months = (r.Months.Count > 0 ? r.Months : [start.Month]).Where(m => m is >= 1 and <= 12).Distinct().Order().ToList();
                if (months.Count == 0)
                {
                    yield break;
                }

                for (var year = start.Year + (int)(since.TotalDays / 366 / n) * n; year < 9000; year += n)
                {
                    foreach (var month in months)
                    {
                        var m = new DateOnly(year, month, 1);
                        foreach (var day in DaysIn(m, r, start.Day))
                        {
                            yield return m.AddDays(day - 1).ToDateTime(time);
                        }
                    }

                    if (year > start.Year + 200)
                    {
                        yield break; // a rule that never matches ("the fifth Monday of February" every second year)
                    }
                }

                break;
        }
    }

    /// <summary>The days of the month starting at <paramref name="month"/> a monthly or yearly rule lands on.</summary>
    private static IEnumerable<int> DaysIn(DateOnly month, ReminderRepeat r, int startDay)
    {
        var length = DateTime.DaysInMonth(month.Year, month.Month);
        if (r.Ordinal == 0)
        {
            return (r.MonthDays.Count > 0 ? r.MonthDays : [startDay]).Select(d => Math.Clamp(d, 1, length)).Distinct().Order();
        }

        var matching = Enumerable.Range(1, length).Where(d => Matches(month.AddDays(d - 1).DayOfWeek, r.OrdinalDay)).ToList();
        return r.Ordinal < 0 ? [matching[^1]] : r.Ordinal <= matching.Count ? [matching[r.Ordinal - 1]] : [];
    }

    private static bool Matches(DayOfWeek day, OrdinalDay kind) => kind switch
    {
        OrdinalDay.Day => true,
        OrdinalDay.Weekday => day is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        OrdinalDay.WeekendDay => day is DayOfWeek.Saturday or DayOfWeek.Sunday,
        _ => FromMonday(day) == kind - OrdinalDay.Monday,
    };

    private static int FromMonday(DayOfWeek day) => ((int)day + 6) % 7;
}

/// <summary>Ticking off a repeating task makes the next one, like a repeating reminder on a phone.</summary>
public static class TaskRepeat
{
    /// <summary>
    /// The task that follows <paramref name="done"/>: a fresh copy (steps unticked) on the next occurrence after both
    /// its own moment and now. Null: it doesn't repeat, or its repeat is over.
    /// </summary>
    public static PlanTask? Next(PlanTask done, DateTime nowLocal)
    {
        if (done.Reminder is not { Repeats: true } reminder
            || reminder.NextAfter(reminder.Start > nowLocal ? reminder.Start : nowLocal) is not { } next)
        {
            return null;
        }

        return done with
        {
            Id = NextId(done.Id),
            Date = done.Date is null && done.CarriedOverFrom is null ? null : DateOnly.FromDateTime(next),
            Notes = ResetSteps(done.Notes),
            EventId = null,
            CompletedAt = null,
            CarriedOverFrom = null,
            ColumnId = null,
            Rank = null,
            SprintId = null,
            Reminder = reminder.StartingAt(next),
            CreatedAt = default,
            UpdatedAt = default,
        };
    }

    /// <summary>Made from the task's own id, so ticking it off on two devices makes one next task, not two.</summary>
    public static Guid NextId(Guid id) => new(SHA256.HashData(id.ToByteArray()).AsSpan(0, 16));

    private static string? ResetSteps(string? notes)
    {
        if (notes is null)
        {
            return null;
        }

        foreach (var block in NoteDocument.Parse(notes).Where(b => b is { Kind: NoteBlockKind.Check, Checked: true }))
        {
            notes = NoteDocument.ToggleCheck(notes, block.Line);
        }

        return notes;
    }
}
