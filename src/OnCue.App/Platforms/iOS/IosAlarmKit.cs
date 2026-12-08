using System.Runtime.InteropServices;
using Foundation;

namespace OnCue;

internal enum AlarmKitState
{
    /// <summary>iOS &lt; 26, or the app was built without the AlarmKit bridge.</summary>
    Unavailable = -1,
    NotDetermined = 0,
    Denied = 1,
    Authorized = 2,
}

/// <summary>
/// Calls the Swift AlarmKit bridge (<c>src/OnCue.AlarmKit</c>, linked as OnCueAlarmKit.xcframework) through its C
/// functions. <c>ONCUE_ALARMKIT</c> is defined when the framework is linked (CI builds it on a Mac first) and for the
/// Windows compile check; a Mac build without it gets the stub below and keeps the notification chain.
/// </summary>
internal static unsafe class IosAlarmKit
{
    private static readonly Lazy<bool> OpenIntent = new(FindOpenIntent);

    /// <summary>
    /// The App Intent that makes a system alarm's Stop open OnCue is registered in this build (M26, DECISIONS §34):
    /// iOS only runs an intent its metadata (<c>Metadata.appintents</c> in the app bundle, made by CI) describes. An
    /// alarm given an intent iOS doesn't know might not stop at all, so without the metadata none is used.
    /// </summary>
    public static bool CanOpenApp => OpenIntent.Value;

    private static bool FindOpenIntent()
    {
        try
        {
            var actions = Path.Combine(NSBundle.MainBundle.BundlePath, "Metadata.appintents", "extract.actionsdata");
            var found = Linked && File.Exists(actions) && File.ReadAllText(actions).Contains("OpenOnCueIntent", StringComparison.Ordinal);
            Console.WriteLine($"OnCue AlarmKit: open-app intent {(found ? "registered" : "not in this build")}");
            return found;
        }
        catch (Exception)
        {
            return false;
        }
    }

#if ONCUE_ALARMKIT
    private static Action<string>? _onAlerting;

    /// <summary>The Swift bridge is in this build.</summary>
    public static bool Linked => true;

    public static AlarmKitState State => (AlarmKitState)oncue_alarmkit_state();

    public static Task<AlarmKitState> RequestAsync()
    {
        var done = new TaskCompletionSource<AlarmKitState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(done);
        oncue_alarmkit_request(GCHandle.ToIntPtr(handle), &OnRequested);
        return done.Task;
    }

    /// <summary>Makes AlarmKit's alarms match <paramref name="json"/> (see OnCueAlarmKit.swift for the shape).</summary>
    /// <returns>How many alarms failed (-1: nothing could be done) and the last error.</returns>
    public static Task<(int Failures, string? Error)> SyncAsync(string json)
    {
        var done = new TaskCompletionSource<(int, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(done);
        var text = Marshal.StringToCoTaskMemUTF8(json);
        try
        {
            // Swift copies the string before it returns.
            oncue_alarmkit_sync((byte*)text, GCHandle.ToIntPtr(handle), &OnSynced);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }

        return done.Task;
    }

    public static void StopAlerting() => oncue_alarmkit_stop_alerting();

    /// <summary>Calls back (on any thread) with the ids of the alarms ringing now, comma-separated, whenever they change.</summary>
    public static void Observe(Action<string> onAlerting)
    {
        _onAlerting = onAlerting;
        oncue_alarmkit_observe(&OnAlerting);
    }

    [UnmanagedCallersOnly]
    private static void OnRequested(IntPtr context, int state)
    {
        var handle = GCHandle.FromIntPtr(context);
        var done = (TaskCompletionSource<AlarmKitState>)handle.Target!;
        handle.Free();
        done.TrySetResult((AlarmKitState)state);
    }

    [UnmanagedCallersOnly]
    private static void OnSynced(IntPtr context, int failures, byte* error)
    {
        var handle = GCHandle.FromIntPtr(context);
        var done = (TaskCompletionSource<(int, string?)>)handle.Target!;
        handle.Free();
        done.TrySetResult((failures, error is null ? null : Marshal.PtrToStringUTF8((IntPtr)error)));
    }

    [UnmanagedCallersOnly]
    private static void OnAlerting(byte* ids)
    {
        try
        {
            _onAlerting?.Invoke(ids is null ? "" : Marshal.PtrToStringUTF8((IntPtr)ids) ?? "");
        }
        catch (Exception)
        {
            // Never let an exception cross back into Swift.
        }
    }

    [DllImport("__Internal")]
    private static extern int oncue_alarmkit_state();

    [DllImport("__Internal")]
    private static extern void oncue_alarmkit_request(IntPtr context, delegate* unmanaged<IntPtr, int, void> callback);

    [DllImport("__Internal")]
    private static extern void oncue_alarmkit_sync(byte* json, IntPtr context, delegate* unmanaged<IntPtr, int, byte*, void> callback);

    [DllImport("__Internal")]
    private static extern void oncue_alarmkit_stop_alerting();

    [DllImport("__Internal")]
    private static extern void oncue_alarmkit_observe(delegate* unmanaged<byte*, void> callback);

    /// <summary>Reloads one widget kind (M25): WidgetKit has no .NET binding, so the bridge does it.</summary>
    public static void ReloadWidgets(string kind)
    {
        var text = Marshal.StringToCoTaskMemUTF8(kind);
        try
        {
            oncue_widgets_reload((byte*)text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    [DllImport("__Internal")]
    private static extern void oncue_widgets_reload(byte* kind);
#else
    public static void ReloadWidgets(string kind)
    {
    }

    public static bool Linked => false;

    public static AlarmKitState State => AlarmKitState.Unavailable;

    public static Task<AlarmKitState> RequestAsync() => Task.FromResult(AlarmKitState.Unavailable);

    public static Task<(int Failures, string? Error)> SyncAsync(string json) => Task.FromResult((-1, (string?)"AlarmKit bridge not linked"));

    public static void StopAlerting()
    {
    }

    public static void Observe(Action<string> onAlerting)
    {
    }
#endif
}
