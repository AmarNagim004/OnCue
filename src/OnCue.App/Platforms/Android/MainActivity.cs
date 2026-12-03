using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;

namespace OnCue;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
// webcal:// subscription links (browsers, mail, school portals).
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataSchemes = ["webcal", "webcals"])]
// "Open with" / share for calendar files.
[IntentFilter([Intent.ActionView, Intent.ActionSend], Categories = [Intent.CategoryDefault],
    DataMimeTypes = ["text/calendar", "text/x-vcalendar", "application/ics", "text/x-vcard-calendar"])]
public class MainActivity : MauiAppCompatActivity
{
    private const string ActionShowRing = "com.oncue.app.SHOW_RING";
    private const string ExtraRing = "oncue.ring";

    /// <summary>Opens the ringing screen (full-screen intent and the ringing notification).</summary>
    public static Intent RingIntent(Context context, Guid alarmId) =>
        new Intent(context, typeof(MainActivity)).SetAction(ActionShowRing).PutExtra(ExtraRing, alarmId.ToString())
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop)!;

    /// <summary>Tapping the alarm icon in the status bar / clock: just open the app.</summary>
    public static Intent ShowAlarmsIntent(Context context) =>
        new Intent(context, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop)!;

    /// <summary>A widget tap (M25): opens <paramref name="link"/> (oncue://open/...) in OnCue.</summary>
    public static Intent LinkIntent(Context context, string link) =>
        new Intent(context, typeof(MainActivity)).SetAction(Intent.ActionView).SetData(Android.Net.Uri.Parse(link))
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop)!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        HandleRing(Intent); // before the window is shown, so it appears over the lock screen straight away
        base.OnCreate(savedInstanceState);
        SyncJobService.Schedule(this);
        AndroidIncoming.Handle(this, Intent);
    }

    /// <summary>OnCue is on screen (started and not yet stopped; a permission dialog on top keeps it so).</summary>
    public static bool IsVisible { get; private set; }

    protected override void OnStart()
    {
        base.OnStart();
        IsVisible = true;
    }

    /// <summary>
    /// Back in OnCue while a ring is going (also one saved by a process that died, M25 5.0): its ringing screen
    /// opens again, which brings the sound back if the ringing service is gone.
    /// </summary>
    protected override void OnResume()
    {
        base.OnResume();
        IPlatformApplication.Current?.Services.GetService<OnCue.Core.Alarms.AlarmService>()?.ResumeRing();
    }

    protected override void OnStop()
    {
        IsVisible = false;
        base.OnStop();
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleRing(intent);
        AndroidIncoming.Handle(this, intent);
    }

    /// <summary>
    /// While an alarm rings, the volume keys do nothing: they neither turn the alarm down (it's held at 100 %) nor
    /// dismiss or hide the ringing screen. Only Stop / the mission does.
    /// </summary>
    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e is not null && AlarmRingService.RingingId is not null
            && e.KeyCode is Keycode.VolumeUp or Keycode.VolumeDown or Keycode.VolumeMute)
        {
            return true;
        }

        return base.DispatchKeyEvent(e);
    }

    /// <summary>While an alarm rings, the app shows over the lock screen and turns the screen on.</summary>
    public void ShowOverLockScreen(bool on)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(27))
        {
            SetShowWhenLocked(on);
            SetTurnScreenOn(on);
        }
        else
        {
#pragma warning disable CA1422 // pre-27 window flags
            const WindowManagerFlags flags = WindowManagerFlags.ShowWhenLocked | WindowManagerFlags.TurnScreenOn;
            if (on) Window?.AddFlags(flags); else Window?.ClearFlags(flags);
#pragma warning restore CA1422
        }

        if (on) Window?.AddFlags(WindowManagerFlags.KeepScreenOn); else Window?.ClearFlags(WindowManagerFlags.KeepScreenOn);
    }

    private void HandleRing(Intent? intent)
    {
        if (intent?.Action != ActionShowRing || !Guid.TryParse(intent.GetStringExtra(ExtraRing), out _))
        {
            return;
        }

        ShowOverLockScreen(true);
        // The ring service already told Core; ask the UI to (re)open the ringing screen.
        IPlatformApplication.Current?.Services.GetService<OnCue.Core.Alarms.AlarmService>()?.RequestShowRing();
    }
}
