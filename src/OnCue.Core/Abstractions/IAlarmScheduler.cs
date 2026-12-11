using OnCue.Core.Alarms;

namespace OnCue.Core.Abstractions;

public enum AlarmPermission
{
    Notifications,
    /// <summary>Android 12+: exact alarms (granted by USE_EXACT_ALARM on 13+; may be revoked on 12).</summary>
    ExactAlarms,
    /// <summary>Android 14+: show the ringing screen over the lock screen.</summary>
    FullScreen,
    /// <summary>Android: battery optimisation can delay or kill the ringing service on some phones.</summary>
    Battery,
    /// <summary>Android 10+ physical activity, iOS motion: only for the Steps mission.</summary>
    Motion,
    /// <summary>iOS 26+: AlarmKit (real alarms through silent mode and Focus). Without it iOS falls back to notifications.</summary>
    SystemAlarms,
    /// <summary>Android: "Display over other apps", so the ringing screen comes back on top when the user leaves it.</summary>
    AppearOnTop,

    /// <summary>
    /// Android: the phone maker's own setting that keeps apps running (Samsung "Never sleeping apps", Xiaomi
    /// "Autostart"). It can't be read, so it is offered, never listed as a problem.
    /// </summary>
    MakerKeepAwake,
}

/// <summary>iOS: whether alarms can be system alarms (AlarmKit), and if not, why.</summary>
public enum SystemAlarmState
{
    /// <summary>Not iOS.</summary>
    NotApplicable,

    /// <summary>iOS older than 26.</summary>
    OsTooOld,

    /// <summary>This build has no AlarmKit bridge.</summary>
    NotInBuild,

    NotAsked,
    Denied,
    Allowed,
}

/// <summary>How the platform makes a ring keep going until the mission is done.</summary>
public enum RingStyle
{
    /// <summary>Android: one OS alarm per ring; the ringing service keeps sounding until the mission is done.</summary>
    Single,

    /// <summary>iOS without AlarmKit: a chain of notifications one minute apart (they count against the 64 budget).</summary>
    NotificationChain,

    /// <summary>
    /// iOS 26+ (AlarmKit): one system alarm per ring. An alarm with a mission also gets follow-up alarms that ring
    /// again after "Stop" on the lock screen, until the mission is done in the app.
    /// </summary>
    SystemAlarms,
}

/// <summary>What could stop an alarm from ringing properly on this device.</summary>
public sealed record AlarmPermissions
{
    /// <summary>iOS 26+: AlarmKit authorisation. Granted where it doesn't apply.</summary>
    public NotificationAccess SystemAlarms { get; init; } = NotificationAccess.Granted;

    public NotificationAccess Notifications { get; init; } = NotificationAccess.Granted;

    public bool ExactAlarms { get; init; } = true;

    public bool FullScreen { get; init; } = true;

    public bool BatteryUnrestricted { get; init; } = true;

    /// <summary>Android: may bring the ringing screen back over other apps. True where it doesn't apply.</summary>
    public bool AppearOnTop { get; init; } = true;

    /// <summary>iOS: how alarms ring here (system alarms or notifications) and why.</summary>
    public SystemAlarmState SystemAlarmState { get; init; } = SystemAlarmState.NotApplicable;

    /// <summary>Android: the phone maker whose keep-apps-running setting OnCue can open ("samsung", "xiaomi"), or null.</summary>
    public string? MakerKeepAwake { get; init; }

    public IEnumerable<AlarmPermission> Problems
    {
        get
        {
            if (SystemAlarms != NotificationAccess.Granted) yield return AlarmPermission.SystemAlarms;
            if (Notifications != NotificationAccess.Granted) yield return AlarmPermission.Notifications;
            if (!ExactAlarms) yield return AlarmPermission.ExactAlarms;
            if (!FullScreen) yield return AlarmPermission.FullScreen;
            if (!BatteryUnrestricted) yield return AlarmPermission.Battery;
            if (!AppearOnTop) yield return AlarmPermission.AppearOnTop;
        }
    }
}

/// <summary>The sound and vibration of a ring in progress.</summary>
/// <param name="Sound">A bundled sound's key or an imported one's (<c>custom:{id}</c>); the platform falls back to the default sound.</param>
/// <param name="Vibration">The vibration pattern while <paramref name="Vibrate"/> is on (<see cref="VibrationPatterns"/>; null = Basic).</param>
public sealed record RingingSound(Guid AlarmId, string Title, string Sound, bool Vibrate, bool GradualVolume, bool IsTest, string? Vibration = null)
{
    /// <summary>The pattern to play, or null when the ring doesn't vibrate.</summary>
    public VibrationPattern? Pattern => Vibrate ? VibrationPatterns.Get(Vibration) : null;
}

/// <summary>A wake-up check's question (M28): shown at <paramref name="At"/>; unanswered, the alarm rings again at <paramref name="Until"/>.</summary>
public sealed record WakeCheckPrompt(Guid AlarmId, DateTimeOffset At, DateTimeOffset Until, string Title, string Body);

/// <summary>
/// Arms alarms with the OS and controls the ringing sound. Android: AlarmManager alarm-clocks and a foreground
/// service that rings until the mission is done. iOS 26+: AlarmKit system alarms with follow-ups; older iOS (or
/// AlarmKit not allowed): chains of notifications plus in-app sound. Web: nothing rings (alarms can be set up there;
/// a test plays in the page).
/// </summary>
public interface IAlarmScheduler
{
    /// <summary>Alarms ring with the app closed.</summary>
    bool CanRing { get; }

    /// <summary>How rings are kept going. Can change at runtime (iOS: AlarmKit allowed or not).</summary>
    RingStyle Style { get; }

    /// <summary>Makes exactly these rings armed (rings in the past are ignored; others armed before are cancelled).</summary>
    Task ArmAsync(IReadOnlyList<ScheduledRing> rings);

    Task<AlarmPermissions> GetPermissionsAsync();

    /// <summary>Asks for the permission, or opens the system screen where it is granted. False when not possible here.</summary>
    Task<bool> FixAsync(AlarmPermission permission);

    /// <summary>Starts ringing now (test alarm, or the app shows a ring). Does nothing if this alarm is already ringing.</summary>
    Task StartRingingAsync(RingingSound sound);

    Task StopRingingAsync();

    /// <summary>Lowers the sound for a while (the user is working on the mission); it returns to full by itself.</summary>
    void Duck(TimeSpan duration);

    /// <summary>Plays a sound once in the editor; null stops it.</summary>
    Task PreviewAsync(string? soundKey);

    /// <summary>Plays a few seconds of a vibration pattern in the editor (M27); null stops it.</summary>
    Task PreviewVibrationAsync(string? pattern) => Task.CompletedTask;

    /// <summary>
    /// Wake-up checks (M28): makes exactly these questions scheduled or showing; any other one (waiting or already shown)
    /// is removed. The rings after unanswered checks come through <see cref="ArmAsync"/>.
    /// </summary>
    Task ArmChecksAsync(IReadOnlyList<WakeCheckPrompt> prompts) => Task.CompletedTask;
}

/// <summary>Motion sensors for the Shake and Steps missions.</summary>
public interface IMotionSensors
{
    SensorAvailability Shake { get; }

    /// <summary>Whether step counting works; with <paramref name="request"/> it asks for the permission first if needed.</summary>
    Task<SensorAvailability> GetStepsAsync(bool request);

    /// <summary>Accelerometer samples in g (gravity included) with a monotonic timestamp. Dispose to stop.</summary>
    IDisposable StartShake(Action<double, double, double, TimeSpan> onSample);

    /// <summary>Steps taken since the call. Dispose to stop.</summary>
    IDisposable StartSteps(Action<int> onSteps);
}
