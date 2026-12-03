using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;

namespace OnCue.UI.Services;

/// <summary>
/// When to refresh subscriptions while the app is open: on start, on resume, and every 15 minutes
/// (each source still only syncs when its own interval is due). Background refresh is platform code.
/// </summary>
public sealed class SyncCoordinator(CalendarStore store, CalendarSyncService sync, OnCue.Core.Calendars.Manual.ManualEventService manual,
    OnCue.Core.Calendars.Manual.WorkScheduleService schedules, OnCue.Core.Reminders.ReminderService reminders, OnCue.Core.Alarms.AlarmService alarms, OnCue.Core.WakeUp.WakeUpService wakeUp,
    OnCue.Core.Accounts.AccountService account, OnCue.Core.Planner.PlanRolloverService rollover, OnCue.Core.Widgets.WidgetService widgets, TimeProvider clock) : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(15);
    private ITimer? _timer;
    private int _started;

    /// <summary>Loads data and kicks off a due-sync. Safe to call more than once.</summary>
    public async Task StartAsync()
    {
        await store.EnsureLoadedAsync();
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        _ = StartAccountAsync();
        _ = RegenerateManualAsync();
        _ = RunDueAsync();
        // Alarms first: they reserve their notification slots before reminders plan (iOS budget).
        _ = RearmAlarmsAsync();
        // Follows every data change from here on (debounced) and plans the first window now.
        reminders.Start();
        // Wake-up alarms follow data changes too (debounced) and are generated for the coming week now.
        wakeUp.Start();
        // Unfinished tasks go back to their project when their work/school day is over.
        rollover.Start();
        // Home-screen widgets follow every change too (debounced), and take what an iOS widget queued.
        widgets.Start();
        _ = RefreshWidgetsAsync();
        _timer = clock.CreateTimer(_ => _ = RunDueAsync(), null, Tick, Tick);
    }

    /// <summary>App came back to the foreground.</summary>
    public void OnResumed()
    {
        _ = account.SyncNowAsync();     // changes made on other devices while away
        _ = RunDueAsync();
        reminders.RequestReschedule(); // time moved on: roll the reminder window forward
        _ = RearmAlarmsAsync();         // settles rings that happened while away (iOS chains)
        wakeUp.RequestRegenerate();     // a new day: roll the wake-up week forward
        rollover.RequestRun();          // days ended while away: unfinished tasks go back to their projects
        _ = RefreshWidgetsAsync();      // ticks made in a widget, and a fresh snapshot
    }

    private async Task RefreshWidgetsAsync()
    {
        try
        {
            await widgets.RefreshNowAsync();
        }
        catch (Exception)
        {
            // The widgets keep their last snapshot; the next change writes a new one.
        }
    }

    /// <summary>Account sync (M15): loads the link, then pushes and pulls once.</summary>
    private async Task StartAccountAsync()
    {
        try
        {
            await account.StartAsync();
            await account.SyncNowAsync();
        }
        catch (Exception)
        {
            // Sync problems show on the Account page; the app works on local data regardless.
        }
    }

    private async Task RearmAlarmsAsync()
    {
        try
        {
            await alarms.RearmAsync();
        }
        catch (Exception)
        {
            // Armed alarms stay as they were; the next start or edit tries again.
        }
    }

    public Task<IReadOnlyList<SyncReport>> RefreshAllAsync() => sync.SyncDueAsync(force: true);

    private async Task RunDueAsync()
    {
        try
        {
            await sync.SyncDueAsync();
            reminders.RequestReschedule(); // also when nothing changed: the window rolls forward every tick
            wakeUp.RequestRegenerate();
        }
        catch (Exception)
        {
            // Sync failures are recorded per source; never crash the app from a timer.
        }
    }

    private async Task RegenerateManualAsync()
    {
        try
        {
            if (OperatingSystem.IsBrowser())
            {
                await manual.RegenerateAsync();
                await schedules.RegenerateAllAsync();
            }
            else
            {
                // Off the UI thread: the first iCalendar pass loads the time-zone database (seconds on a phone).
                await Task.Run(async () =>
                {
                    if (manual.Source is null && store.Schedules.Count == 0)
                    {
                        OnCue.Core.Calendars.Manual.ManualEventService.WarmUp(clock);
                    }

                    await manual.RegenerateAsync();
                    await schedules.RegenerateAllAsync();
                });
            }
        }
        catch (Exception)
        {
            // Keeps the previous occurrences; the next start tries again.
        }
    }

    public void Dispose() => _timer?.Dispose();
}
