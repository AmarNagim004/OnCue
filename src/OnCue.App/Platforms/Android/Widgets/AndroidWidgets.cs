using System.Collections.Concurrent;
using System.Text.Json;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;
using OnCue.Core.Abstractions;
using OnCue.Core.Planner;
using OnCue.Core.Storage;
using OnCue.Core.Widgets;

namespace OnCue.Widgets;

/// <summary>
/// The Android side of the widgets (M25, DECISIONS §33): writes <c>files/widgets.json</c> and redraws the widgets
/// whose part changed. The providers run in OnCue's own process, so a tick from the widget goes straight to
/// <see cref="PlannerStore"/>: there's no queue of actions as on iOS.
/// </summary>
public sealed class AndroidWidgetHost : IWidgetHost
{
    public bool Supported => true;

    public Task WriteAsync(string json)
    {
        WidgetFile.Write(Android.App.Application.Context, json);
        return Task.CompletedTask;
    }

    public void Reload(WidgetKinds kinds)
    {
        var context = Android.App.Application.Context;
        WidgetRenderer.UpdateAll(context, kinds);
        WidgetSchedule.Arm(context);
    }

    public Task<IReadOnlyList<WidgetAction>> TakeActionsAsync() => Task.FromResult<IReadOnlyList<WidgetAction>>([]);
}

/// <summary>The snapshot on disk, read once per write, and the ticks drawn before the next snapshot arrives.</summary>
internal static class WidgetFile
{
    private const string Name = "widgets.json";
    private static readonly Lock Gate = new();
    private static WidgetSnapshot? _cached;
    private static long _cachedStamp;

    /// <summary>Tasks ticked in the widget (task id → done) until the app writes the snapshot that has them.</summary>
    public static ConcurrentDictionary<string, bool> Ticks { get; } = new();

    private static string PathOf(Context context) => System.IO.Path.Combine(context.FilesDir!.AbsolutePath, Name);

    public static void Write(Context context, string json)
    {
        var path = PathOf(context);
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
        lock (Gate)
        {
            _cached = JsonSerializer.Deserialize(json, CoreJson.Default.WidgetSnapshot);
            _cachedStamp = File.GetLastWriteTimeUtc(path).Ticks;
        }

        Ticks.Clear();
    }

    public static WidgetSnapshot? Read(Context context)
    {
        var path = PathOf(context);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var stamp = File.GetLastWriteTimeUtc(path).Ticks;
            lock (Gate)
            {
                if (_cached is not null && stamp == _cachedStamp)
                {
                    return _cached;
                }
            }

            var snapshot = JsonSerializer.Deserialize(File.ReadAllText(path), CoreJson.Default.WidgetSnapshot);
            lock (Gate)
            {
                _cached = snapshot;
                _cachedStamp = stamp;
            }

            return snapshot;
        }
        catch (Exception)
        {
            return null; // a half-written or older file: "Open OnCue once" until the app writes a new one
        }
    }
}

/// <summary>
/// Redraws the widgets when their text changes (<see cref="WidgetView.NextRefresh"/>): a non-waking alarm, so a
/// phone that's asleep isn't woken for it; the widgets are redrawn when the screen comes back on.
/// </summary>
internal static class WidgetSchedule
{
    private const int RequestCode = 0x0A2E;

    public static void Arm(Context context)
    {
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager manager)
        {
            return;
        }

        var pending = PendingIntent.GetBroadcast(context, RequestCode,
            new Intent(context, typeof(WidgetRefreshReceiver)).SetAction(WidgetRefreshReceiver.ActionRefresh),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!WidgetRenderer.AnyPlaced(context) || WidgetFile.Read(context) is not { } snapshot
            || WidgetView.NextRefresh(snapshot, now) is not { } at)
        {
            manager.Cancel(pending);
            return;
        }

        // A minute's text may be a few seconds late; the rest can wait a minute.
        var window = at - now <= 120 ? 5_000L : 60_000L;
        manager.SetWindow(AlarmType.Rtc, at * 1000, window, pending);
    }
}

/// <summary>Redraws at the scheduled moment; on a new day the snapshot itself is rebuilt (today's tasks change).</summary>
[BroadcastReceiver(Name = "com.oncue.app.widgets.WidgetRefreshReceiver", Exported = false)]
public sealed class WidgetRefreshReceiver : BroadcastReceiver
{
    public const string ActionRefresh = "com.oncue.app.widgets.REFRESH";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null)
        {
            return;
        }

        var snapshot = WidgetFile.Read(context);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var newDay = snapshot is null || snapshot.Days.Count == 0 || WidgetView.Today(snapshot, now)?.Date != snapshot.Days[0].Date;
        WidgetRenderer.UpdateAll(context, WidgetKinds.All);
        if (!newDay || IPlatformApplication.Current?.Services.GetService<WidgetService>() is not { } widgets)
        {
            WidgetSchedule.Arm(context);
            return;
        }

        var pending = GoAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await widgets.RefreshNowAsync();
            }
            catch (Exception)
            {
                // The widgets keep the old snapshot (its day words still follow the clock).
            }
            finally
            {
                WidgetRenderer.UpdateAll(context, WidgetKinds.All);
                WidgetSchedule.Arm(context);
                pending?.Finish();
            }
        });
    }
}

/// <summary>
/// The check of a task in the Tasks widget. Not exported: only the widget's own PendingIntent reaches it. The tick
/// shows at once, the task is ticked off in <see cref="PlannerStore"/> (sync and repeats as usual), and the next
/// snapshot folds it away.
/// </summary>
[BroadcastReceiver(Name = "com.oncue.app.widgets.WidgetActionReceiver", Exported = false)]
public sealed class WidgetActionReceiver : BroadcastReceiver
{
    public const string ActionToggle = "com.oncue.app.widgets.TOGGLE";

    /// <summary>How long a ticked task lingers before the widget folds it away (as OcTaskRow does).</summary>
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(1.5);

    public static Intent ToggleIntent(Context context, string taskId, bool done) =>
        new Intent(context, typeof(WidgetActionReceiver)).SetAction(ActionToggle)
            .SetData(Android.Net.Uri.Parse($"oncue-widget://toggle/{taskId}/{(done ? 1 : 0)}"))!;

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.Action != ActionToggle || intent.Data?.PathSegments is not [var id, var flag]
            || !Guid.TryParse(id, out var taskId))
        {
            return;
        }

        var done = flag == "1";
        WidgetFile.Ticks[id] = done;
        WidgetRenderer.UpdateAll(context, WidgetKinds.Tasks);

        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<PlannerStore>() is not { } planner)
        {
            return;
        }

        var widgets = services.GetService<WidgetService>();
        var pending = GoAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await planner.EnsureLoadedAsync();
                if (planner.GetTask(taskId) is { } task && task.IsDone != done)
                {
                    await planner.SetDoneAsync(taskId, done);
                }

                await Task.Delay(Linger);
                if (widgets is not null)
                {
                    await widgets.RefreshNowAsync();
                }
            }
            catch (Exception)
            {
                WidgetFile.Ticks.TryRemove(id, out _);
            }
            finally
            {
                WidgetRenderer.UpdateAll(context, WidgetKinds.Tasks);
                pending?.Finish();
            }
        });
    }
}

/// <summary>The three widgets share their life cycle; each draws its own part of the snapshot.</summary>
public abstract class OnCueWidget : AppWidgetProvider
{
    protected abstract WidgetKinds Kind { get; }

    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || manager is null || ids is null)
        {
            return;
        }

        foreach (var id in ids)
        {
            WidgetRenderer.Update(context, manager, Kind, id);
        }

        WidgetSchedule.Arm(context);
        if (WidgetFile.Read(context) is null)
        {
            // Placed before OnCue wrote a snapshot (or after it was cleared): build one now.
            BuildFirstSnapshot(context);
        }
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int appWidgetId, Bundle? newOptions)
    {
        if (context is not null && manager is not null)
        {
            WidgetRenderer.Update(context, manager, Kind, appWidgetId);
        }
    }

    public override void OnDisabled(Context? context)
    {
        if (context is not null)
        {
            WidgetSchedule.Arm(context); // cancels when no widget is left
        }
    }

    private void BuildFirstSnapshot(Context context)
    {
        if (IPlatformApplication.Current?.Services.GetService<WidgetService>() is not { } widgets)
        {
            return;
        }

        var pending = GoAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await widgets.RefreshNowAsync();
                WidgetRenderer.UpdateAll(context, WidgetKinds.All);
                WidgetSchedule.Arm(context);
            }
            catch (Exception)
            {
                // "Open OnCue once" stays until the app writes one.
            }
            finally
            {
                pending?.Finish();
            }
        });
    }
}

[BroadcastReceiver(Name = "com.oncue.app.widgets.UpNextWidget", Label = "@string/widget_up_next_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_up_next_info")]
public sealed class UpNextWidget : OnCueWidget
{
    protected override WidgetKinds Kind => WidgetKinds.UpNext;
}

[BroadcastReceiver(Name = "com.oncue.app.widgets.AlarmWidget", Label = "@string/widget_alarm_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_alarm_info")]
public sealed class AlarmWidget : OnCueWidget
{
    protected override WidgetKinds Kind => WidgetKinds.Alarm;
}

[BroadcastReceiver(Name = "com.oncue.app.widgets.TasksWidget", Label = "@string/widget_tasks_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_tasks_info")]
public sealed class TasksWidget : OnCueWidget
{
    protected override WidgetKinds Kind => WidgetKinds.Tasks;
}
