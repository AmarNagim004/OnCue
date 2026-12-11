namespace OnCue.Core.Alarms;

public enum MissionKind
{
    /// <summary>No mission: the alarm can be stopped straight away.</summary>
    None,
    Math,
    Shake,
    Steps,
}

public enum MissionDifficulty
{
    Easy,
    Medium,
    Hard,
}

/// <summary>What has to be done before an alarm can be stopped.</summary>
public sealed record MissionSettings
{
    public MissionKind Kind { get; init; } = MissionKind.Math;

    public MissionDifficulty Difficulty { get; init; } = MissionDifficulty.Medium;

    /// <summary>Math: problems (1–10). Shake: shakes. Steps: steps.</summary>
    public int Count { get; init; } = 3;

    public static int DefaultCount(MissionKind kind) => kind switch
    {
        MissionKind.Math => 3,
        MissionKind.Shake => 30,
        MissionKind.Steps => 20,
        _ => 0,
    };

    public static (int Min, int Max) CountRange(MissionKind kind) => kind switch
    {
        MissionKind.Math => (1, 10),
        MissionKind.Shake => (10, 100),
        MissionKind.Steps => (10, 200),
        _ => (0, 0),
    };

    public MissionSettings Normalized()
    {
        var (min, max) = CountRange(Kind);
        return this with { Count = Kind == MissionKind.None ? 0 : Math.Clamp(Count, min, max) };
    }
}

public sealed record SnoozeSettings
{
    public bool Enabled { get; init; } = true;

    public int Minutes { get; init; } = 5;

    /// <summary>How often snooze may be used per ring. 0 = unlimited.</summary>
    public int MaxCount { get; init; } = 3;
}

/// <summary>An alarm the user set. Persisted in the <c>alarms</c> collection.</summary>
public sealed record Alarm
{
    public required Guid Id { get; init; }

    /// <summary>Wall-clock time in the device's zone (an alarm follows the phone across zones and DST).</summary>
    public required TimeOnly Time { get; init; }

    public string? Label { get; init; }

    public bool Enabled { get; init; } = true;

    /// <summary>Days it repeats on. Empty = rings once (then turns itself off).</summary>
    public IReadOnlyList<DayOfWeek> RepeatDays { get; init; } = [];

    /// <summary>
    /// Key of a bundled sound (<see cref="AlarmSounds"/>) or an imported one (<c>custom:{id}</c>, M27). A device
    /// without that imported sound rings the default one.
    /// </summary>
    public string Sound { get; init; } = AlarmSounds.Default;

    /// <summary>Start soft and get louder over 30 seconds.</summary>
    public bool GradualVolume { get; init; } = true;

    public bool Vibrate { get; init; } = true;

    /// <summary>How it vibrates while <see cref="Vibrate"/> is on (<see cref="VibrationPatterns"/>). Null = Basic (M27).</summary>
    public string? Vibration { get; init; }

    public SnoozeSettings Snooze { get; init; } = new();

    public MissionSettings Mission { get; init; } = new();

    /// <summary>A one-off alarm skips this date ("Skip next" on a repeating alarm also uses it).</summary>
    public DateOnly? SkipDate { get; init; }

    /// <summary>
    /// One-off alarms: the earliest moment they may ring (set when turned on), so an alarm for 07:00 set at 08:00
    /// rings tomorrow and is not rescheduled for today after it rang.
    /// </summary>
    public DateTimeOffset? NotBefore { get; init; }

    /// <summary>
    /// Rings once on exactly this date (wake-up alarms), never on a later day. Null = the next occurrence of
    /// <see cref="Time"/> (or the repeat days).
    /// </summary>
    public DateOnly? Date { get; init; }

    /// <summary>
    /// A quick alarm ("in 30 min"): a one-off whose <see cref="Time"/> keeps its seconds. It removes itself once it
    /// has rung and been dealt with, or when it's turned off (DECISIONS §20).
    /// </summary>
    public bool Quick { get; init; }

    /// <summary>Set when a wake-up rule made this alarm (see <see cref="WakeUp.WakeUpPlanner"/>).</summary>
    public WakeUp.WakeUpLink? WakeUp { get; init; }

    /// <summary>
    /// Wake-up check (M28): this many minutes after the alarm is stopped, OnCue asks whether you're awake; without an
    /// answer within <see cref="WakeCheck.AnswerWithin"/> it rings again. Null or 0 = off.
    /// </summary>
    public int? WakeCheckMinutes { get; init; }

    /// <summary>The wake-up check is on.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasWakeCheck => WakeCheckMinutes is > 0;

    /// <summary>
    /// The ring is only over once it's stopped in OnCue (a mission, or a wake-up check that has to know when it was
    /// stopped). iOS system alarms of such alarms get follow-ups and come back after the lock-screen Stop.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool StopsInApp => Mission.Kind != MissionKind.None || HasWakeCheck;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public bool Repeats => Date is null && RepeatDays.Count > 0;

    public bool IsWakeUp => WakeUp is not null;
}

/// <summary>The wake-up check's rules (M28, DECISIONS §37).</summary>
public static class WakeCheck
{
    /// <summary>After "Are you awake?" appears, this long to answer before the alarm rings again.</summary>
    public static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a check is kept after its ring again was due, so the ring (which may reach the app a little late)
    /// still knows it followed a missed check. Nothing asks or arms it in that time.
    /// </summary>
    public static readonly TimeSpan KeepAfterRing = TimeSpan.FromMinutes(10);

    /// <summary>Minutes after the stop the editor offers.</summary>
    public static readonly IReadOnlyList<int> Choices = [3, 5, 10, 15];

    /// <summary>What turning the check on picks.</summary>
    public const int DefaultMinutes = 5;
}

/// <summary>
/// The alarm sounds bundled with the app (wwwroot/sounds; linked into Android raw and the iOS bundle), and the keys
/// of imported ones (<see cref="CustomSound"/>, M27).
/// </summary>
public static class AlarmSounds
{
    public const string Default = "sunrise";

    /// <summary>Imported sounds: <c>custom:</c> and the sound's id (32 hex digits).</summary>
    public const string CustomPrefix = "custom:";

    /// <summary>Keys in display order. Each has a ≤ 30 s file <c>alarm_{key}.wav</c> (iOS plays it once per notification).</summary>
    public static readonly IReadOnlyList<string> All = ["sunrise", "classic", "pulse", "bright"];

    /// <summary>The bundled file for a key; the default sound's for an imported or unknown one.</summary>
    public static string FileName(string key) => $"alarm_{(All.Contains(key) ? key : Default)}.wav";

    public static bool IsBundled(string? key) => key is not null && All.Contains(key);

    public static string CustomKey(Guid id) => CustomPrefix + id.ToString("N");

    public static bool TryCustomId(string? key, out Guid id)
    {
        id = default;
        return key is not null && key.StartsWith(CustomPrefix, StringComparison.Ordinal)
            && Guid.TryParseExact(key.AsSpan(CustomPrefix.Length), "N", out id);
    }

    public static bool IsCustom(string? key) => TryCustomId(key, out _);
}
