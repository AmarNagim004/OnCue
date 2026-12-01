namespace OnCue.Core.Alarms;

/// <summary>One ring the platform must have armed: the alarm's next ring or a snoozed one.</summary>
public sealed record ScheduledRing
{
    public required Guid AlarmId { get; init; }

    /// <summary>Stable key: <c>{alarmId:N}:next</c> or <c>{alarmId:N}:snooze</c>.</summary>
    public required string Key { get; init; }

    public required DateTimeOffset At { get; init; }

    public bool IsSnooze { get; init; }

    public required string Title { get; init; }

    public required string Sound { get; init; }

    public bool Vibrate { get; init; }

    public bool GradualVolume { get; init; }

    /// <summary>iOS only: how many follow-up notifications (one a minute, the first at <see cref="At"/>).</summary>
    public int ChainLength { get; init; } = 1;

    public static string MakeKey(Guid alarmId, bool snooze) => $"{alarmId:N}:{(snooze ? "snooze" : "next")}";
}

/// <summary>Snoozes and the ring in progress, persisted so a restart (or the Android service process) keeps them.</summary>
public sealed record AlarmRuntime
{
    public const string DocumentId = "runtime";

    /// <summary>Alarm id → when its snooze ends.</summary>
    public IReadOnlyDictionary<Guid, DateTimeOffset> SnoozedUntil { get; init; } = new Dictionary<Guid, DateTimeOffset>();

    /// <summary>Alarm id → snoozes used in the current ring.</summary>
    public IReadOnlyDictionary<Guid, int> SnoozeCount { get; init; } = new Dictionary<Guid, int>();

    /// <summary>The alarm that is ringing (or whose mission is open), if any.</summary>
    public Guid? Ringing { get; init; }

    public DateTimeOffset? RingingSince { get; init; }

    /// <summary>Alarm id → the ring the platform was last given (to notice one-off alarms that rang while we weren't running).</summary>
    public IReadOnlyDictionary<Guid, DateTimeOffset> Armed { get; init; } = new Dictionary<Guid, DateTimeOffset>();

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>
/// Which rings to arm. Android arms one AlarmManager alarm-clock per ring; iOS can't keep a ringing sound going,
/// so each ring becomes a chain of notifications one minute apart that only stops when the mission is done in the
/// app. Chains count against iOS's 64-notification budget, so they are sized to fit <see cref="MaxChainSlots"/>.
/// </summary>
public static class AlarmPlanner
{
    /// <summary>Notification slots alarms may take on iOS; reminders share what is left of the 64.</summary>
    public const int MaxChainSlots = 40;

    public const int MaxChainLength = 15;

    public const int MinChainLength = 3;

    public static IReadOnlyList<ScheduledRing> Plan(IEnumerable<Alarm> alarms, AlarmRuntime runtime, DateTimeOffset now,
        TimeZoneInfo zone, Func<Alarm, string> title, bool useChains)
    {
        var rings = new List<ScheduledRing>();
        foreach (var alarm in alarms)
        {
            if (runtime.SnoozedUntil.TryGetValue(alarm.Id, out var until) && until > now)
            {
                rings.Add(Ring(alarm, until, snooze: true, title));
            }

            if (AlarmSchedule.NextRing(alarm, now, zone) is { } next)
            {
                rings.Add(Ring(alarm, next, snooze: false, title));
            }
        }

        rings.Sort((a, b) => a.At.CompareTo(b.At));
        if (!useChains || rings.Count == 0)
        {
            return rings;
        }

        var chain = ChainLength(rings.Count);
        return rings.Select(r => r with { ChainLength = chain }).ToList();
    }

    /// <summary>Follow-ups per ring so all rings fit in <see cref="MaxChainSlots"/> (at least <see cref="MinChainLength"/>).</summary>
    public static int ChainLength(int rings) =>
        rings == 0 ? 0 : Math.Clamp(MaxChainSlots / rings, MinChainLength, MaxChainLength);

    /// <summary>Notification slots the rings take (what reminders must leave free).</summary>
    public static int Slots(IReadOnlyList<ScheduledRing> rings) => rings.Sum(r => r.ChainLength);

    private static ScheduledRing Ring(Alarm alarm, DateTimeOffset at, bool snooze, Func<Alarm, string> title) => new()
    {
        AlarmId = alarm.Id,
        Key = ScheduledRing.MakeKey(alarm.Id, snooze),
        At = at,
        IsSnooze = snooze,
        Title = title(alarm),
        Sound = alarm.Sound,
        Vibrate = alarm.Vibrate,
        GradualVolume = alarm.GradualVolume,
    };
}

/// <summary>Sound level rules while ringing.</summary>
public static class RingVolume
{
    /// <summary>Gradual volume: from this fraction to full over <see cref="RampTime"/>.</summary>
    public const double RampStart = 0.15;

    public static readonly TimeSpan RampTime = TimeSpan.FromSeconds(30);

    /// <summary>While the user works on the mission the sound may drop to this level…</summary>
    public const double Ducked = 0.25;

    /// <summary>…and returns to full after this long without interaction.</summary>
    public static readonly TimeSpan DuckFor = TimeSpan.FromSeconds(20);

    public static double Level(TimeSpan elapsed, bool gradual)
    {
        if (!gradual || elapsed >= RampTime)
        {
            return 1;
        }

        var t = Math.Max(0, elapsed.TotalSeconds) / RampTime.TotalSeconds;
        return RampStart + (1 - RampStart) * t;
    }
}
