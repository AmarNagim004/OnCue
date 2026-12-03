using BackgroundTasks;
using Foundation;
using OnCue.Core.Calendars.Sync;
using OnCue.UI.Services;

namespace OnCue;

/// <summary>
/// iOS background refresh (BGAppRefreshTask, best effort: iOS decides when it runs) and
/// "Open in OnCue" for .ics / .vcs files and webcal:// links.
/// </summary>
internal static class IosIntegration
{
    public const string RefreshTaskId = "com.oncue.app.refresh";

    /// <summary>Must run before the app finishes launching.</summary>
    public static void RegisterBackgroundRefresh() =>
        BGTaskScheduler.Shared.Register(RefreshTaskId, null, task => HandleRefresh((BGAppRefreshTask)task));

    public static void ScheduleBackgroundRefresh()
    {
        var request = new BGAppRefreshTaskRequest(RefreshTaskId)
        {
            EarliestBeginDate = NSDate.FromTimeIntervalSinceNow(TimeSpan.FromHours(1).TotalSeconds),
        };
        BGTaskScheduler.Shared.Submit(request, out _);
    }

    private static void HandleRefresh(BGAppRefreshTask task)
    {
        ScheduleBackgroundRefresh(); // keep the chain going
        var sync = IPlatformApplication.Current?.Services.GetService<CalendarSyncService>();
        if (sync is null)
        {
            task.SetTaskCompleted(false);
            return;
        }

        // Not `using`: the work below outlives this method, so the source is disposed when it finishes.
        var cancel = new CancellationTokenSource();
        task.ExpirationHandler = cancel.Cancel;
        var account = IPlatformApplication.Current?.Services.GetService<OnCue.Core.Accounts.AccountService>();
        _ = Task.Run(async () =>
        {
            var ok = true;
            try
            {
                // Account sync first (M15): alarms and events changed on another device arrive before re-arming.
                if (account is not null)
                {
                    await account.StartAsync();
                    await account.SyncNowAsync(cancel.Token, wait: true);
                }
            }
            catch (Exception)
            {
                // Sync problems show on the Account page; the local refresh below still runs.
            }

            try
            {
                await sync.SyncDueAsync(cancellationToken: cancel.Token);
            }
            catch (Exception)
            {
                ok = false;
            }

            try
            {
                // Wake-up alarms first: they take notification slots before reminders plan.
                var wakeUp = IPlatformApplication.Current?.Services.GetService<OnCue.Core.WakeUp.WakeUpService>();
                if (wakeUp is not null)
                {
                    await wakeUp.RegenerateAsync();
                }

                var alarms = IPlatformApplication.Current?.Services.GetService<OnCue.Core.Alarms.AlarmService>();
                if (alarms is not null)
                {
                    await alarms.RearmAsync(); // arms the next rings that now fit the budget
                }
            }
            catch (Exception)
            {
                ok = false;
            }

            try
            {
                // Roll the 64-notification window forward even if the sync failed.
                var reminders = IPlatformApplication.Current?.Services.GetService<OnCue.Core.Reminders.ReminderService>();
                if (reminders is not null)
                {
                    await reminders.RescheduleAsync(cancel.Token);
                }
            }
            catch (Exception)
            {
                ok = false;
            }

            task.ExpirationHandler = null;
            cancel.Dispose();
            task.SetTaskCompleted(ok);
        });
    }

    /// <summary>Scene lifecycle: URLs opened while running, or the ones that launched the app.</summary>
    public static bool OpenUrls(NSSet<UIKit.UIOpenUrlContext>? contexts)
    {
        var handled = false;
        foreach (var context in contexts?.ToArray() ?? [])
        {
            handled |= OpenUrl(context.Url);
        }

        return handled;
    }

    public static bool OpenUrl(NSUrl url)
    {
        // A widget tap (oncue://open/...). Anything else with our scheme (oncue://auth) isn't ours to take.
        if (url.Scheme == OnCue.Core.Widgets.AppLink.Scheme)
        {
            return IPlatformApplication.Current?.Services.GetService<AppLinks>()?.Open(url.AbsoluteString) ?? false;
        }

        var incoming = IPlatformApplication.Current?.Services.GetService<IncomingImports>();
        if (incoming is null)
        {
            return false;
        }

        if (url.Scheme is "webcal" or "webcals")
        {
            incoming.Enqueue(new IncomingImport.Link(url.AbsoluteString!));
            return true;
        }

        if (!url.IsFileUrl)
        {
            return false;
        }

        var scoped = url.StartAccessingSecurityScopedResource();
        try
        {
            var path = url.Path!;
            if (new FileInfo(path).Length > 5 * 1024 * 1024)
            {
                return false;
            }

            incoming.Enqueue(new IncomingImport.File(Path.GetFileName(path), File.ReadAllText(path)));
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        finally
        {
            if (scoped)
            {
                url.StopAccessingSecurityScopedResource();
            }
        }
    }
}
