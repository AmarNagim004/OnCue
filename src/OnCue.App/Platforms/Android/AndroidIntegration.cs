using Android.App;
using Android.App.Job;
using Android.Content;
using Android.Provider;
using OnCue.Core.Calendars.Sync;
using OnCue.UI.Services;

namespace OnCue;

/// <summary>
/// Periodic background calendar refresh. Uses the platform JobScheduler directly (what WorkManager uses
/// under the hood on API 23+) to avoid AndroidX version conflicts with MAUI. Only sources that are due sync.
/// </summary>
[Service(Name = "com.oncue.app.SyncJobService", Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public sealed class SyncJobService : JobService
{
    private const int JobId = 4101;

    public static void Schedule(Context context)
    {
        if (context.GetSystemService(JobSchedulerService) is not JobScheduler scheduler || scheduler.GetPendingJob(JobId) is not null)
        {
            return;
        }

        var job = new JobInfo.Builder(JobId, new ComponentName(context, Java.Lang.Class.FromType(typeof(SyncJobService))))
            .SetRequiredNetworkType(NetworkType.Any)!
            .SetPeriodic((long)TimeSpan.FromHours(1).TotalMilliseconds)!
            .SetPersisted(true)! // survives reboots (RECEIVE_BOOT_COMPLETED)
            .Build();
        if (job is not null)
        {
            scheduler.Schedule(job);
        }
    }

    public override bool OnStartJob(JobParameters? parameters)
    {
        var sync = IPlatformApplication.Current?.Services.GetService<CalendarSyncService>();
        var reminders = IPlatformApplication.Current?.Services.GetService<OnCue.Core.Reminders.ReminderService>();
        var wakeUp = IPlatformApplication.Current?.Services.GetService<OnCue.Core.WakeUp.WakeUpService>();
        if (sync is null || parameters is null)
        {
            return false;
        }

        var account = IPlatformApplication.Current?.Services.GetService<OnCue.Core.Accounts.AccountService>();
        _ = Task.Run(async () =>
        {
            var retry = false;
            try
            {
                // Account sync first (M15): alarms and events changed on another device arrive before re-arming.
                if (account is not null)
                {
                    await account.StartAsync();
                    await account.SyncNowAsync(wait: true);
                }
            }
            catch (Exception)
            {
                // Sync problems show on the Account page; the local refresh below still runs.
            }

            try
            {
                await sync.SyncDueAsync();
            }
            catch (Exception)
            {
                retry = true;
            }

            try
            {
                // Move wake-up alarms when the feed moved the first event (and roll the week forward).
                if (wakeUp is not null)
                {
                    await wakeUp.RegenerateAsync();
                }
            }
            catch (Exception)
            {
                // Generated alarms stay as they were; the next run or app open tries again.
            }

            try
            {
                // Roll the reminder window forward (and pick up feed changes) even if the sync failed.
                if (reminders is not null)
                {
                    await reminders.RescheduleAsync();
                }
            }
            catch (Exception)
            {
                // Pending reminders stay as they were; the next run or app open tries again.
            }

            try
            {
                // The widgets follow what the sync brought in (M25).
                if (IPlatformApplication.Current?.Services.GetService<OnCue.Core.Widgets.WidgetService>() is { } widgets)
                {
                    await widgets.RefreshNowAsync();
                }
            }
            catch (Exception)
            {
                // They keep the last snapshot.
            }

            JobFinished(parameters, retry);
        });
        return true; // work continues on a background thread
    }

    public override bool OnStopJob(JobParameters? parameters) => true; // reschedule if the system stops us
}

/// <summary>Turns "Open with OnCue" intents (.ics / .vcs files, webcal:// links) into IncomingImports.</summary>
internal static class AndroidIncoming
{
    private const long MaxBytes = 5 * 1024 * 1024;

    public static void Handle(Activity activity, Intent? intent)
    {
        if (intent is null)
        {
            return;
        }

        // A widget tap (M25): MainActivity is named explicitly in the widget's PendingIntent, so no filter for the
        // oncue scheme is exported (oncue://auth stays with AuthCallbackActivity).
        if (intent.Action == Intent.ActionView && intent.Data is { Scheme: OnCue.Core.Widgets.AppLink.Scheme } link)
        {
            if (IPlatformApplication.Current?.Services.GetService<AppLinks>()?.Open(link.ToString()) == true)
            {
                ClearIntent(activity);
            }

            return;
        }

        var incoming = IPlatformApplication.Current?.Services.GetService<IncomingImports>();
        if (incoming is null)
        {
            return;
        }

        var uri = intent.Action == Intent.ActionSend ? SharedStream(intent) : intent.Data;
        if (uri is null)
        {
            return;
        }

        if (uri.Scheme is "webcal" or "webcals")
        {
            incoming.Enqueue(new IncomingImport.Link(uri.ToString()!));
            ClearIntent(activity);
            return;
        }

        if (uri.Scheme is not ("content" or "file"))
        {
            return;
        }

        try
        {
            using var stream = activity.ContentResolver?.OpenInputStream(uri);
            if (stream is null)
            {
                return;
            }

            using var limited = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (limited.Length + read > MaxBytes)
                {
                    return;
                }

                limited.Write(buffer, 0, read);
            }

            var text = System.Text.Encoding.UTF8.GetString(limited.GetBuffer(), 0, (int)limited.Length);
            incoming.Enqueue(new IncomingImport.File(DisplayName(activity, uri) ?? "calendar.ics", text));
            ClearIntent(activity);
        }
        catch (Java.Lang.Exception)
        {
            // Unreadable or revoked URI: nothing to import.
        }
        catch (IOException)
        {
        }
    }

    private static Android.Net.Uri? SharedStream(Intent intent) =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
            ? intent.GetParcelableExtra(Intent.ExtraStream, Java.Lang.Class.FromType(typeof(Android.Net.Uri))) as Android.Net.Uri
#pragma warning disable CA1422 // pre-33 overload
            : intent.GetParcelableExtra(Intent.ExtraStream) as Android.Net.Uri;
#pragma warning restore CA1422

    private static string? DisplayName(Activity activity, Android.Net.Uri uri)
    {
        using var cursor = activity.ContentResolver?.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
        return cursor is not null && cursor.MoveToFirst() ? cursor.GetString(0) : uri.LastPathSegment;
    }

    /// <summary>Don't re-import the same file on rotation / activity recreation.</summary>
    private static void ClearIntent(Activity activity) => activity.Intent = new Intent(Intent.ActionMain);
}

/// <summary>Receives <c>oncue://auth</c> when a Google sign-in in the Custom Tab finishes (M15).</summary>
[Activity(NoHistory = true, LaunchMode = Android.Content.PM.LaunchMode.SingleTop, Exported = true)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "oncue", DataHost = "auth")]
public sealed class AuthCallbackActivity : Microsoft.Maui.Authentication.WebAuthenticatorCallbackActivity;
