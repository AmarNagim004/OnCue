namespace OnCue.Core.Alarms;

/// <summary>What just happened to a ring in progress (DECISIONS §33).</summary>
public enum RingEvent
{
    /// <summary>iOS: the system alert (AlarmKit) stopped: "slide to stop", a volume or side button.</summary>
    AlertStopped,

    /// <summary>The app is being closed (iOS WillTerminate, Android task removed).</summary>
    Terminating,

    /// <summary>A regular tick while the app rings the alarm itself.</summary>
    Tick,

    /// <summary>The app (or Android's ringing service) started again with a ring still saved.</summary>
    ProcessRestart,
}

public enum RingActionKind
{
    /// <summary>Nothing to do: the mission is done, the alarm is snoozed, it's a test, or it isn't due yet.</summary>
    None,

    /// <summary>Show the system alert again at <see cref="RingAction.At"/> (iOS: a new AlarmKit alarm).</summary>
    AlertAgain,

    /// <summary>Keep the backup (iOS follow-up, Android dead-man's switch) at <see cref="RingAction.At"/>.</summary>
    KeepBackup,

    /// <summary>Start ringing again now (sound and screen).</summary>
    Resume,

    /// <summary>The sound rests until <see cref="RingAction.At"/> (after a long ring), then comes back.</summary>
    Rest,

    /// <summary>The ring is too old to mean anything any more: end it.</summary>
    GiveUp,
}

public enum RingPlatform
{
    Android,
    Ios,
}

/// <summary>A ring in progress as the guard sees it.</summary>
/// <param name="Since">When it started ringing.</param>
/// <param name="Done">The mission is done (or the ring was stopped in the app).</param>
public sealed record RingState(Guid AlarmId, DateTimeOffset Since, bool HasMission, bool IsTest, bool Done = false, bool Snoozed = false);

public sealed record RingAction(RingActionKind Kind, DateTimeOffset? At = null)
{
    public static readonly RingAction None = new(RingActionKind.None);
}

/// <summary>
/// The rules that make an alarm hard to silence before its mission is done, shared by both phones (M25 part 5).
/// Layers bring each other back: silencing one starts the next within seconds. Pure: the platforms ask, and do.
/// </summary>
public static class RingGuard
{
    /// <summary>A system alert that was stopped without the mission comes back this soon.</summary>
    public static readonly TimeSpan AgainAfter = TimeSpan.FromSeconds(3);

    /// <summary>iOS: while OnCue rings, its system backup stays this far ahead…</summary>
    public static readonly TimeSpan IosBackupLead = TimeSpan.FromSeconds(20);

    /// <summary>…pushed on this often.</summary>
    public static readonly TimeSpan IosBackupEvery = TimeSpan.FromSeconds(10);

    /// <summary>Android: while ringing, an exact alarm stays this far ahead, so a dead process rings again…</summary>
    public static readonly TimeSpan AndroidBackupLead = TimeSpan.FromSeconds(10);

    /// <summary>…pushed on this often.</summary>
    public static readonly TimeSpan AndroidBackupEvery = TimeSpan.FromSeconds(5);

    /// <summary>After ringing this long without an answer, the sound rests…</summary>
    public static readonly TimeSpan MaxSound = TimeSpan.FromMinutes(30);

    /// <summary>…for this long, then rings again.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMinutes(5);

    /// <summary>A ring older than this is over (nobody is there to answer it); it ends quietly.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(3);

    public static RingAction Decide(RingState ring, RingEvent e, DateTimeOffset now, RingPlatform platform)
    {
        if (ring.Done || ring.Snoozed || ring.IsTest)
        {
            return RingAction.None;
        }

        if (now - ring.Since >= GiveUpAfter)
        {
            return new RingAction(RingActionKind.GiveUp);
        }

        switch (e)
        {
            case RingEvent.AlertStopped:
                // A plain alarm is stopped by the system Stop, as before; a mission isn't.
                return ring.HasMission ? new RingAction(RingActionKind.AlertAgain, now + AgainAfter) : RingAction.None;

            case RingEvent.Terminating:
                return platform == RingPlatform.Ios
                    ? new RingAction(RingActionKind.AlertAgain, now + AgainAfter)
                    : new RingAction(RingActionKind.Resume);

            case RingEvent.ProcessRestart:
                return IsResting(ring.Since, now, out var until)
                    ? new RingAction(RingActionKind.Rest, until)
                    : new RingAction(RingActionKind.Resume);

            case RingEvent.Tick:
                if (IsResting(ring.Since, now, out var restUntil))
                {
                    return new RingAction(RingActionKind.Rest, restUntil);
                }

                return new RingAction(RingActionKind.KeepBackup, now + (platform == RingPlatform.Ios ? IosBackupLead : AndroidBackupLead));

            default:
                return RingAction.None;
        }
    }

    /// <summary>
    /// The sound plays for <see cref="MaxSound"/>, rests for <see cref="Rest"/>, and so on: a stuck player or a
    /// phone left at home doesn't ring for hours on end, but nothing ends silently either.
    /// </summary>
    public static bool IsResting(DateTimeOffset since, DateTimeOffset now, out DateTimeOffset until)
    {
        var cycle = MaxSound + Rest;
        var elapsed = now - since;
        if (elapsed < TimeSpan.Zero)
        {
            until = default;
            return false;
        }

        var inCycle = TimeSpan.FromTicks(elapsed.Ticks % cycle.Ticks);
        if (inCycle < MaxSound)
        {
            until = default;
            return false;
        }

        until = now + (cycle - inCycle);
        return true;
    }
}
