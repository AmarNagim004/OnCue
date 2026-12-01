using OnCue.Core.Abstractions;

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

    /// <summary>The alarm has a mission (with system alarms it then gets follow-ups and no system snooze button).</summary>
    public bool HasMission { get; init; }

    /// <summary>Minutes a snooze lasts; 0 = snoozing isn't allowed (any more).</summary>
    public int SnoozeMinutes { get; init; }

    /// <summary>iOS: how many rings in the chain, the first at <see cref="At"/>, then every <see cref="ChainEvery"/>.</summary>
    public int ChainLength { get; init; } = 1;

    public TimeSpan ChainEvery { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>The ring in progress (kept going while its mission is open), not a planned one.</summary>
    public bool IsActive => Key.EndsWith(":active", StringComparison.Ordinal);

    public IEnumerable<DateTimeOffset> ChainTimes()
    {
        for (var i = 0; i < ChainLength; i++)
        {
            yield return At + ChainEvery * i;
        }
    }

    public static string MakeKey(Guid alarmId, bool snooze) => $"{alarmId:N}:{(snooze ? "snooze" : "next")}";

    public static string ActiveKey(Guid alarmId) => $"{alarmId:N}:active";
}

/// <summary>One iOS system alarm (AlarmKit) to schedule: a ring or one of its follow-ups.</summary>
/// <param name="Id">Stable for the same alarm, time and look, so re-arming leaves unchanged alarms alone.</param>
/// <param name="SnoozeMinutes">The system snooze button's length; 0 = no snooze button.</param>
public sealed record SystemAlarm(Guid Id, Guid AlarmId, DateTimeOffset At, string Title, string Sound, int SnoozeMinutes, bool IsFollowUp);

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
/// Which rings to arm. Android arms one AlarmManager alarm-clock per ring. iOS with AlarmKit arms one system alarm
/// per ring, plus follow-ups for alarms with a mission (they ring again after "Stop" until the mission is done in
/// the app). iOS without AlarmKit can't keep a sound going, so each ring becomes a chain of notifications one minute
/// apart; chains count against the 64-notification budget, so they are sized to fit <see cref="MaxChainSlots"/>.
/// </summary>
public static class AlarmPlanner
{
    /// <summary>Notification slots alarms may take on iOS; reminders share what is left of the 64.</summary>
    public const int MaxChainSlots = 40;

    public const int MaxChainLength = 15;

    public const int MinChainLength = 3;

    /// <summary>System alarms (AlarmKit): follow-ups after a mission alarm's first ring…</summary>
    public const int FollowUps = 10;

    /// <summary>…this far apart (an unanswered alarm keeps ringing by itself; this is for after "Stop").</summary>
    public static readonly TimeSpan FollowUpEvery = TimeSpan.FromMinutes(2);

    /// <summary>System alarms armed at once (AlarmKit documents no limit; later rings are armed on the next re-arm).</summary>
    public const int MaxSystemAlarms = 48;

    public static IReadOnlyList<ScheduledRing> Plan(IEnumerable<Alarm> alarms, AlarmRuntime runtime, DateTimeOffset now,
        TimeZoneInfo zone, Func<Alarm, string> title, RingStyle style)
    {
        var rings = new List<ScheduledRing>();
        foreach (var alarm in alarms)
        {
            if (runtime.SnoozedUntil.TryGetValue(alarm.Id, out var until) && until > now)
            {
                rings.Add(Ring(alarm, until, snooze: true, title, runtime));
            }

            if (AlarmSchedule.NextRing(alarm, now, zone) is { } next)
            {
                rings.Add(Ring(alarm, next, snooze: false, title, runtime));
            }
        }

        rings.Sort((a, b) => a.At.CompareTo(b.At));
        return rings.Count == 0 ? rings : style switch
        {
            RingStyle.NotificationChain => Chains(rings),
            RingStyle.SystemAlarms => FollowUpSeries(rings),
            _ => rings,
        };
    }

    /// <summary>
    /// The ring in progress, kept going while its mission is open in the app. Notification chains continue from when
    /// it started; system alarms ring again from <see cref="FollowUpEvery"/> after now, in case the user leaves the
    /// app without finishing (while the ringing screen is in front, the app silences them itself).
    /// </summary>
    public static ScheduledRing ActiveRing(Alarm alarm, DateTimeOffset since, DateTimeOffset now, string title, RingStyle style,
        IReadOnlyList<ScheduledRing> planned)
    {
        var ring = Ring(alarm, since, snooze: false, _ => title, new AlarmRuntime()) with { Key = ScheduledRing.ActiveKey(alarm.Id) };
        return style == RingStyle.SystemAlarms
            ? ring with { At = now + FollowUpEvery, ChainLength = FollowUps, ChainEvery = FollowUpEvery, SnoozeMinutes = 0 }
            : ring with { ChainLength = planned.Count == 0 ? MaxChainLength : planned[0].ChainLength };
    }

    /// <summary>
    /// How long after its ring an alarm still counts as ringing when nobody answered it in the app (the app opens
    /// then shows its ringing screen). Zero when the system ring was all there is to it.
    /// </summary>
    public static TimeSpan RingWindow(Alarm alarm, RingStyle style) => style switch
    {
        RingStyle.NotificationChain => TimeSpan.FromMinutes(MaxChainLength),
        RingStyle.SystemAlarms when alarm.Mission.Kind != MissionKind.None => FollowUpEvery * (FollowUps + 1),
        _ => TimeSpan.Zero,
    };

    /// <summary>
    /// The system alarms for these rings: each ring's chain from now on. A ring with a mission has no snooze button
    /// (it would collide with its follow-ups; the app's ringing screen snoozes), and its follow-ups say what to do.
    /// </summary>
    /// <param name="followUpTitle">{0} = the ring's title.</param>
    public static IReadOnlyList<SystemAlarm> SystemAlarms(IEnumerable<ScheduledRing> rings, DateTimeOffset now, string followUpTitle)
    {
        var result = new List<SystemAlarm>();
        foreach (var ring in rings)
        {
            var i = 0;
            foreach (var at in ring.ChainTimes())
            {
                var followUp = i++ > 0 || ring.IsActive;
                if (at <= now)
                {
                    continue;
                }

                var title = followUp ? string.Format(System.Globalization.CultureInfo.CurrentCulture, followUpTitle, ring.Title) : ring.Title;
                var sound = AlarmSounds.FileName(ring.Sound);
                var snooze = followUp || ring.HasMission ? 0 : ring.SnoozeMinutes;
                result.Add(new SystemAlarm(SystemAlarmId(ring.AlarmId, at, title, sound, snooze), ring.AlarmId, at, title, sound, snooze, followUp));
            }
        }

        return result;
    }

    /// <summary>A stable id from everything the system alarm shows, so an unchanged alarm keeps its id.</summary>
    public static Guid SystemAlarmId(Guid alarmId, DateTimeOffset at, string title, string sound, int snoozeMinutes)
    {
        var text = $"{alarmId:N}|{at.ToUnixTimeSeconds()}|{title}|{sound}|{snoozeMinutes}";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static List<ScheduledRing> FollowUpSeries(List<ScheduledRing> rings)
    {
        // Follow-ups stop where the next ring starts (a wake-up series takes over from itself), and rings that
        // don't fit wait for the next re-arm (open, resume, background refresh).
        var planned = new List<ScheduledRing>(rings.Count);
        var count = 0;
        for (var i = 0; i < rings.Count; i++)
        {
            var length = 1;
            if (rings[i].HasMission)
            {
                length = FollowUps + 1;
                if (i + 1 < rings.Count)
                {
                    var gap = (int)Math.Floor((rings[i + 1].At - rings[i].At) / FollowUpEvery);
                    length = Math.Clamp(gap, 1, length);
                }
            }

            if (count + length > MaxSystemAlarms)
            {
                break;
            }

            count += length;
            planned.Add(rings[i] with { ChainLength = length, ChainEvery = FollowUpEvery });
        }

        return planned;
    }

    private static List<ScheduledRing> Chains(List<ScheduledRing> rings)
    {
        // A chain stops where the next ring starts (a wake-up series takes over from itself), and rings that
        // don't fit in the budget wait: the app re-arms on every open, resume and background refresh.
        var chain = ChainLength(rings.Count);
        var planned = new List<ScheduledRing>(rings.Count);
        var slots = 0;
        for (var i = 0; i < rings.Count; i++)
        {
            var length = chain;
            if (i + 1 < rings.Count)
            {
                var gap = (int)Math.Floor((rings[i + 1].At - rings[i].At).TotalMinutes);
                length = Math.Clamp(gap, 1, chain);
            }

            if (slots + length > MaxChainSlots)
            {
                break;
            }

            slots += length;
            planned.Add(rings[i] with { ChainLength = length });
        }

        return planned;
    }

    /// <summary>Follow-ups per ring so all rings fit in <see cref="MaxChainSlots"/> (at least <see cref="MinChainLength"/>).</summary>
    public static int ChainLength(int rings) =>
        rings == 0 ? 0 : Math.Clamp(MaxChainSlots / rings, MinChainLength, MaxChainLength);

    /// <summary>Notification slots the rings take (what reminders must leave free).</summary>
    public static int Slots(IReadOnlyList<ScheduledRing> rings) => rings.Sum(r => r.ChainLength);

    private static ScheduledRing Ring(Alarm alarm, DateTimeOffset at, bool snooze, Func<Alarm, string> title, AlarmRuntime runtime)
    {
        var used = snooze ? runtime.SnoozeCount.GetValueOrDefault(alarm.Id) : 0;
        var canSnooze = alarm.Snooze.Enabled && (alarm.Snooze.MaxCount == 0 || used < alarm.Snooze.MaxCount);
        return new ScheduledRing
        {
            AlarmId = alarm.Id,
            Key = ScheduledRing.MakeKey(alarm.Id, snooze),
            At = at,
            IsSnooze = snooze,
            Title = title(alarm),
            Sound = alarm.Sound,
            Vibrate = alarm.Vibrate,
            GradualVolume = alarm.GradualVolume,
            HasMission = alarm.Mission.Kind != MissionKind.None,
            SnoozeMinutes = canSnooze ? alarm.Snooze.Minutes : 0,
        };
    }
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
