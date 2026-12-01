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
}

/// <summary>What could stop an alarm from ringing properly on this device.</summary>
public sealed record AlarmPermissions
{
    public NotificationAccess Notifications { get; init; } = NotificationAccess.Granted;

    public bool ExactAlarms { get; init; } = true;

    public bool FullScreen { get; init; } = true;

    public bool BatteryUnrestricted { get; init; } = true;

    public IEnumerable<AlarmPermission> Problems
    {
        get
        {
            if (Notifications != NotificationAccess.Granted) yield return AlarmPermission.Notifications;
            if (!ExactAlarms) yield return AlarmPermission.ExactAlarms;
            if (!FullScreen) yield return AlarmPermission.FullScreen;
            if (!BatteryUnrestricted) yield return AlarmPermission.Battery;
        }
    }
}

/// <summary>The sound and vibration of a ring in progress.</summary>
public sealed record RingingSound(Guid AlarmId, string Title, string Sound, bool Vibrate, bool GradualVolume, bool IsTest);

/// <summary>
/// Arms alarms with the OS and controls the ringing sound. Android: AlarmManager alarm-clocks and a foreground
/// service that rings until the mission is done. iOS: chains of notifications plus in-app sound. Web: nothing rings
/// (alarms can be set up there; a test plays in the page).
/// </summary>
public interface IAlarmScheduler
{
    /// <summary>Alarms ring with the app closed.</summary>
    bool CanRing { get; }

    /// <summary>iOS: each ring is a chain of notifications that count against the 64-notification budget.</summary>
    bool UsesNotificationChains { get; }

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
