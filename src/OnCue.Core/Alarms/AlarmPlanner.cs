using OnCue.Core.Abstractions;

namespace OnCue.Core.Alarms;

/// <summary>One ring the platform must have armed: the alarm's next ring or a snoozed one.</summary>
public sealed record ScheduledRing
{
    public required Guid AlarmId { get; init; }

    /// <summary>Stable key: <c>{alarmId:N}:next</c>, <c>{alarmId:N}:snooze</c> or <c>{alarmId:N}:check</c> (M28).</summary>
    public required string Key { get; init; }

    public required DateTimeOffset At { get; init; }

    public bool IsSnooze { get; init; }

    public required string Title { get; init; }

    public required string Sound { get; init; }

    public bool Vibrate { get; init; }

    /// <summary>The vibration pattern (<see cref="VibrationPatterns"/>) while <see cref="Vibrate"/> is on; null when off.</summary>
    public string? Vibration { get; init; }

    public bool GradualVolume { get; init; }

    /// <summary>The alarm has a mission (with system alarms it then gets follow-ups and no system snooze button).</summary>
    public bool HasMission { get; init; }

    /// <summary>Minutes a snooze lasts; 0 = snoozing isn't allowed (any more).</summary>
    public int SnoozeMinutes { get; init; }

    /// <summary>iOS: how many rings in the chain, the first at <see cref="At"/>, then every <see cref="ChainEvery"/>.</summary>
    public int ChainLength { get; init; } = 1;

    public TimeSpan ChainEvery { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// System alarms: the exact times of the ring and its follow-ups (the first is <see cref="At"/>), when they aren't
    /// evenly spaced. Null = <see cref="ChainLength"/> rings <see cref="ChainEvery"/> apart.
    /// </summary>
    public IReadOnlyList<DateTimeOffset>? Times { get; init; }

    /// <summary>The ring in progress (kept going while its mission is open), not a planned one.</summary>
    public bool IsActive => Key.EndsWith(":active", StringComparison.Ordinal);

    /// <summary>The ring after an unanswered wake-up check (M28).</summary>
    public bool IsCheck => Key.EndsWith(":check", StringComparison.Ordinal);

    public IEnumerable<DateTimeOffset> ChainTimes()
    {
        if (Times is not null)
        {
            foreach (var at in Times)
            {
                yield return at;
            }

            yield break;
        }

        for (var i = 0; i < ChainLength; i++)
        {
            yield return At + ChainEvery * i;
        }
    }

    /// <summary>When the last ring of the chain sounds.</summary>
    public DateTimeOffset LastTime => Times is { Count: > 0 } t ? t[^1] : At + ChainEvery * Math.Max(0, ChainLength - 1);

    public static string MakeKey(Guid alarmId, bool snooze) => $"{alarmId:N}:{(snooze ? "snooze" : "next")}";

    public static string ActiveKey(Guid alarmId) => $"{alarmId:N}:active";

    public static string CheckKey(Guid alarmId) => $"{alarmId:N}:check";
}

/// <summary>One iOS system alarm (AlarmKit) to schedule: a ring or one of its follow-ups.</summary>
/// <param name="Id">Stable for the same alarm, time and look, so re-arming leaves unchanged alarms alone.</param>
/// <param name="SnoozeMinutes">The system snooze button's length; 0 = no snooze button.</param>
/// <param name="OpensApp">
/// Stop opens OnCue on the ringing screen, and without snooze the second button is "Open OnCue" (M26, DECISIONS §34):
/// every system alarm, as Alarmy does, when this build has the App Intent for it.
/// </param>
public sealed record SystemAlarm(Guid Id, Guid AlarmId, DateTimeOffset At, string Title, string Sound, int SnoozeMinutes, bool IsFollowUp, bool OpensApp = false);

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

    /// <summary>
    /// Wake-up checks waiting (M28): alarm id → when "Are you awake?" appears. Without an answer the alarm rings again
    /// <see cref="WakeCheck.AnswerWithin"/> later.
    /// </summary>
    public IReadOnlyDictionary<Guid, DateTimeOffset>? CheckAt { get; init; }

    /// <summary>The ring in progress came after an unanswered wake-up check (the ringing screen says so).</summary>
    public bool RingingAfterCheck { get; init; }

    /// <summary>Pending checks, never null (older documents don't have them).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<Guid, DateTimeOffset> Checks => CheckAt ?? Empty;

    private static readonly IReadOnlyDictionary<Guid, DateTimeOffset> Empty = new Dictionary<Guid, DateTimeOffset>();

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>
/// Which rings to arm. Android arms one AlarmManager alarm-clock per ring. iOS with AlarmKit arms one system alarm
/// per ring, plus follow-ups for alarms with a mission (they ring again after "Stop" until the mission is done in
/// the app): every 20 s for the first 5 minutes, then every minute up to 30 minutes (DECISIONS §33). Every ring's
/// first alarm is armed before any ring's follow-ups, so long chains never push the next days' alarms out. iOS
/// without AlarmKit can't keep a sound going, so each ring becomes a chain of notifications one minute apart; chains
/// count against the 64-notification budget, so they are sized to fit <see cref="MaxChainSlots"/>.
/// </summary>
public static class AlarmPlanner
{
    /// <summary>Notification slots alarms may take on iOS; reminders share what is left of the 64.</summary>
    public const int MaxChainSlots = 40;

    public const int MaxChainLength = 15;

    public const int MinChainLength = 3;

    /// <summary>System alarms (AlarmKit): a mission alarm's follow-ups come every this often at first…</summary>
    public static readonly TimeSpan FollowUpFast = TimeSpan.FromSeconds(20);

    /// <summary>…for this long…</summary>
    public static readonly TimeSpan FollowUpFastFor = TimeSpan.FromMinutes(5);

    /// <summary>…then every this often…</summary>
    public static readonly TimeSpan FollowUpSlow = TimeSpan.FromMinutes(1);

    /// <summary>…up to this long after the ring (an unanswered alarm keeps ringing by itself; this is for after "Stop").</summary>
    public static readonly TimeSpan FollowUpWindow = TimeSpan.FromMinutes(30);

    /// <summary>When each follow-up rings, after the ring itself (20 s, 40 s, … 4:40, then 5:00, 6:00, … 30:00).</summary>
    public static readonly IReadOnlyList<TimeSpan> FollowUpOffsets = MakeOffsets(FollowUpWindow);

    /// <summary>Follow-ups after a mission alarm's first ring.</summary>
    public static int FollowUps => FollowUpOffsets.Count;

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

            // An unanswered wake-up check rings the alarm again (also a one-off, which turned off when it rang).
            if (runtime.Checks.TryGetValue(alarm.Id, out var prompt) && prompt + WakeCheck.AnswerWithin > now)
            {
                rings.Add(Ring(alarm, prompt + WakeCheck.AnswerWithin, snooze: false, title, runtime) with { Key = ScheduledRing.CheckKey(alarm.Id) });
            }
        }

        rings.Sort((a, b) => a.At.CompareTo(b.At));
        return rings.Count == 0 ? rings : style switch
        {
            RingStyle.NotificationChain => Chains(rings),
            RingStyle.SystemAlarms => FollowUpSeries(rings, null),
            _ => rings,
        };
    }

    /// <summary>
    /// The planned rings plus the ring in progress (<paramref name="active"/>, from <see cref="ActiveRing"/>) first.
    /// With system alarms both share one budget: every ring's first alarm before any follow-ups.
    /// </summary>
    public static IReadOnlyList<ScheduledRing> PlanWithActive(IEnumerable<Alarm> alarms, AlarmRuntime runtime, DateTimeOffset now,
        TimeZoneInfo zone, Func<Alarm, string> title, RingStyle style, Alarm? active, DateTimeOffset since)
    {
        if (style != RingStyle.SystemAlarms)
        {
            var planned = Plan(alarms, runtime, now, zone, title, style).ToList();
            if (style != RingStyle.Single && active is not null)
            {
                planned.Insert(0, ActiveRing(active, since, now, title(active), style, planned));
            }

            return planned;
        }

        var rings = Plan(alarms, runtime, now, zone, title, RingStyle.Single).ToList();
        if (active is null)
        {
            return rings.Count == 0 ? rings : FollowUpSeries(rings, null);
        }

        return FollowUpSeries(rings, ActiveRing(active, since, now, title(active), style, rings));
    }

    /// <summary>
    /// The ring in progress, kept going while its mission is open in the app. Notification chains continue from when
    /// it started. System alarms ring again <see cref="RingGuard.IosBackupLead"/> from now (on a 10 s grid, so a
    /// re-arm moves one alarm only), then on the follow-up times counted from when it started: if OnCue is closed
    /// without finishing, the system takes over within half a minute. While OnCue rings, it pushes this on every
    /// <see cref="RingGuard.IosBackupEvery"/>, so the backup never sounds on top.
    /// </summary>
    public static ScheduledRing ActiveRing(Alarm alarm, DateTimeOffset since, DateTimeOffset now, string title, RingStyle style,
        IReadOnlyList<ScheduledRing> planned)
    {
        var ring = Ring(alarm, since, snooze: false, _ => title, new AlarmRuntime()) with { Key = ScheduledRing.ActiveKey(alarm.Id) };
        if (style != RingStyle.SystemAlarms)
        {
            return ring with { ChainLength = planned.Count == 0 ? MaxChainLength : planned[0].ChainLength };
        }

        var grid = (long)RingGuard.IosBackupEvery.TotalSeconds;
        var leadSeconds = (now + RingGuard.IosBackupLead).ToUnixTimeSeconds();
        var lead = DateTimeOffset.FromUnixTimeSeconds((leadSeconds + grid - 1) / grid * grid);
        var next = planned.Count == 0 ? DateTimeOffset.MaxValue : planned[0].At;
        var times = new List<DateTimeOffset> { lead };
        foreach (var offset in ActiveOffsets)
        {
            var at = since + offset;
            if (times.Count > FollowUps || at >= next)
            {
                break;
            }

            if (at > lead)
            {
                times.Add(at);
            }
        }

        return ring with { At = lead, Times = times, ChainLength = times.Count, SnoozeMinutes = 0 };
    }

    /// <summary>
    /// How long after its ring an alarm still counts as ringing when nobody answered it in the app (the app opens
    /// then shows its ringing screen). Zero when the system ring was all there is to it.
    /// </summary>
    public static TimeSpan RingWindow(Alarm alarm, RingStyle style) => style switch
    {
        RingStyle.NotificationChain => TimeSpan.FromMinutes(MaxChainLength),
        RingStyle.SystemAlarms when alarm.StopsInApp => FollowUpWindow + FollowUpSlow,
        _ => TimeSpan.Zero,
    };

    /// <summary>The ring in progress keeps its follow-ups going every minute after the first half hour.</summary>
    private static readonly IReadOnlyList<TimeSpan> ActiveOffsets = MakeOffsets(RingGuard.GiveUpAfter);

    private static List<TimeSpan> MakeOffsets(TimeSpan window)
    {
        var offsets = new List<TimeSpan>();
        for (var t = FollowUpFast; t < FollowUpFastFor; t += FollowUpFast)
        {
            offsets.Add(t);
        }

        for (var t = FollowUpFastFor; t <= window; t += FollowUpSlow)
        {
            offsets.Add(t);
        }

        return offsets;
    }

    /// <summary>
    /// The system alarms for these rings: each ring's chain from now on. A ring with a mission has no snooze button
    /// (it would collide with its follow-ups; the app's ringing screen snoozes), and its follow-ups say what to do.
    /// </summary>
    /// <param name="followUpTitle">{0} = the ring's title.</param>
    /// <param name="canOpenApp">This build can make Stop open OnCue (its App Intent is registered, M26).</param>
    /// <param name="soundFile">
    /// The sound file the system plays for a sound key (iOS: an imported sound's ≤ 30 s copy in Library/Sounds, M27);
    /// null = <see cref="AlarmSounds.FileName"/>.
    /// </param>
    public static IReadOnlyList<SystemAlarm> SystemAlarms(IEnumerable<ScheduledRing> rings, DateTimeOffset now, string followUpTitle, bool canOpenApp = false,
        Func<string, string>? soundFile = null)
    {
        soundFile ??= AlarmSounds.FileName;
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
                var sound = soundFile(ring.Sound);
                var snooze = followUp || ring.HasMission ? 0 : ring.SnoozeMinutes;
                var opens = canOpenApp;
                result.Add(new SystemAlarm(SystemAlarmId(ring.AlarmId, at, title, sound, snooze, opens), ring.AlarmId, at, title, sound, snooze, followUp, opens));
            }
        }

        return result;
    }

    /// <summary>
    /// The rings OnCue rings itself (iPhone, in the background) keep their system alarm, so the full-screen alarm with
    /// Stop and Snooze shows on the lock screen, but it plays <paramref name="silentSound"/>: while a system alarm
    /// sounds, iOS turns OnCue's own sound down and plays the alarm at the ringer volume. Follow-ups keep their sound:
    /// they're the backup if OnCue is closed mid-ring. A changed sound is a new system alarm (a new id).
    /// </summary>
    public static IReadOnlyList<SystemAlarm> SilenceRungInApp(IEnumerable<SystemAlarm> alarms, Func<Guid, DateTimeOffset, bool> rungInApp,
        string silentSound) =>
        alarms.Select(a => a.IsFollowUp || a.Sound == silentSound || !rungInApp(a.AlarmId, a.At)
                ? a
                : a with
                {
                    Sound = silentSound,
                    Id = SystemAlarmId(a.AlarmId, a.At, a.Title, silentSound, a.SnoozeMinutes, a.OpensApp),
                })
            .ToList();

    /// <summary>
    /// A stable id from everything the system alarm shows and does, so an unchanged alarm keeps its id (and one that
    /// now opens OnCue gets a new one: AlarmKit can't change an alarm's buttons, only replace it).
    /// </summary>
    public static Guid SystemAlarmId(Guid alarmId, DateTimeOffset at, string title, string sound, int snoozeMinutes, bool opensApp = false)
    {
        var text = $"{alarmId:N}|{at.ToUnixTimeSeconds()}|{title}|{sound}|{snoozeMinutes}" + (opensApp ? "|open" : "");
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static List<ScheduledRing> FollowUpSeries(List<ScheduledRing> rings, ScheduledRing? active)
    {
        // Each ring's candidates: its first alarm, then (with a mission) its follow-ups up to where the next ring
        // starts (a wake-up series takes over from itself). The budget goes to every ring's first alarm before any
        // follow-ups, then to the follow-ups of the nearest ring first. Rings that don't fit wait for the next re-arm
        // (open, resume, background refresh).
        var all = new List<ScheduledRing>(rings.Count + 1);
        if (active is not null)
        {
            all.Add(active);
        }

        all.AddRange(rings);
        var candidates = new List<IReadOnlyList<DateTimeOffset>>(all.Count);
        for (var i = 0; i < all.Count; i++)
        {
            var ring = all[i];
            if (ring.IsActive)
            {
                candidates.Add(ring.Times ?? [ring.At]);
                continue;
            }

            var times = new List<DateTimeOffset> { ring.At };
            if (ring.HasMission)
            {
                var next = i + 1 < all.Count ? all[i + 1].At : DateTimeOffset.MaxValue;
                foreach (var offset in FollowUpOffsets)
                {
                    if (ring.At + offset >= next)
                    {
                        break;
                    }

                    times.Add(ring.At + offset);
                }
            }

            candidates.Add(times);
        }

        var firsts = Math.Min(all.Count, MaxSystemAlarms);
        var left = MaxSystemAlarms - firsts;
        var planned = new List<ScheduledRing>(firsts);
        for (var i = 0; i < firsts; i++)
        {
            var take = 1 + Math.Min(left, candidates[i].Count - 1);
            left -= take - 1;
            var times = candidates[i].Take(take).ToList();
            planned.Add(all[i] with { Times = times, ChainLength = times.Count });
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
            Vibration = VibrationPatterns.Effective(alarm.Vibrate, alarm.Vibration),
            GradualVolume = alarm.GradualVolume,
            // A wake-up check counts too: the ring must be stopped in OnCue so it knows when to check (M28).
            HasMission = alarm.StopsInApp,
            SnoozeMinutes = canSnooze ? alarm.Snooze.Minutes : 0,
        };
    }
}

/// <summary>Sound level rules while ringing.</summary>
public static class RingVolume
{
    /// <summary>
    /// Gradual volume starts this far below full (-40 dB: a faint sound with the phone at 100 %) and rises evenly in
    /// decibels, so it also sounds even: the ear hears loudness in decibels, and a straight line in amplitude (as
    /// before, from 0.15 = -16 dB) sounded nearly full from the first second.
    /// </summary>
    public const double RampFromDb = -40;

    /// <summary>The level gradual volume starts at (-40 dB = 0.01).</summary>
    public static readonly double RampStart = Math.Pow(10, RampFromDb / 20);

    /// <summary>How long gradual volume takes to reach full: halfway (30 s) it's at -20 dB.</summary>
    public static readonly TimeSpan RampTime = TimeSpan.FromSeconds(60);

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
        return Math.Pow(10, RampFromDb * (1 - t) / 20);
    }
}
