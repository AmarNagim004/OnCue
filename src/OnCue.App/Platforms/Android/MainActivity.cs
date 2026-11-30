using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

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
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SyncJobService.Schedule(this);
        AndroidIncoming.Handle(this, Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        AndroidIncoming.Handle(this, intent);
    }
}
