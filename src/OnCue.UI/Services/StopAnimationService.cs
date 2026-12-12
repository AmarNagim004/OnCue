using System.Globalization;
using Microsoft.Extensions.Localization;
using OnCue.Core.Calendars;
using OnCue.Core.Storage;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>What plays when an alarm is stopped (Settings → Appearance). <see cref="Off"/> keeps the stopped screen.</summary>
public enum StopAnimation
{
    Automatic,
    Greeting,
    Hush,
    TearOff,
    Off,
}

/// <summary>The overlays in brand/motion/oncue-stop.css.</summary>
public enum StopScene
{
    Greeting,
    Hush,
    TearOff,
}

/// <summary>The texts an overlay shows, worked out by whoever plays it (all through <c>L[...]</c>).</summary>
public sealed record StopTexts
{
    /// <summary>Greeting: "morning", "afternoon" or "evening" (the scene's class).</summary>
    public string TimeOfDay { get; init; } = "morning";

    /// <summary>Greeting: "Good morning"; Hush: "Alarm off".</summary>
    public string Title { get; init; } = "";

    /// <summary>Greeting: the date; Hush: "07:00 · Wake up".</summary>
    public string Sub { get; init; } = "";

    /// <summary>Tear-off: weekday on the strip, the day number, the month and the first event (null: none).</summary>
    public string Weekday { get; init; } = "";

    public string Day { get; init; } = "";

    public string Month { get; init; } = "";

    public string? Note { get; init; }
}

/// <summary>One play of an overlay. <see cref="Covered"/> runs when the screen is fully covered (navigate there),
/// <see cref="Done"/> once it has faded out.</summary>
public sealed record StopPlay(int Id, StopScene Scene, StopTexts Texts, string? BellSelector, Action? Covered, Action? Done);

/// <summary>
/// The stop-alarm animations (DECISIONS §38): the choice, kept per device like the theme, and the overlay that
/// <c>StopOverlay</c> in the app shell renders. The overlay lives in the shell so it survives the navigation from the
/// ringing screen to Today underneath it.
/// </summary>
public sealed class StopAnimationService(UiInterop ui, IStringLocalizer<Strings> L, TimeProvider clock, CalendarStore store)
{
    private const string StorageKey = "stopAnimation";
    private bool _loaded;
    private int _next;
    private int _covered;

    public StopAnimation Preference { get; private set; } = StopAnimation.Automatic;

    /// <summary>What is playing now, if anything.</summary>
    public StopPlay? Current { get; private set; }

    public event Action? Changed;

    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        try
        {
            Preference = Parse(await ui.InvokeAsync<string?>("getLocalPref", StorageKey));
        }
        catch (Exception)
        {
            Preference = StopAnimation.Automatic;
        }
    }

    public async Task SetAsync(StopAnimation preference)
    {
        Preference = preference;
        _loaded = true;
        await ui.TryInvokeVoidAsync("setLocalPref", StorageKey, preference.ToString());
        Changed?.Invoke();
    }

    /// <summary>The scene for a stopped alarm, or null for the plain stopped screen (Off, or reduced motion).</summary>
    public async Task<StopScene?> SceneForAsync(bool quickAlarm)
    {
        await EnsureLoadedAsync();
        if (Preference == StopAnimation.Off || await ReducedMotionAsync())
        {
            return null;
        }

        return Pick(Preference, quickAlarm);
    }

    /// <summary>Automatic: a quick alarm (a nap, a timer) gets the short Hush, every other alarm the greeting.</summary>
    public static StopScene? Pick(StopAnimation preference, bool quickAlarm) => preference switch
    {
        StopAnimation.Off => null,
        StopAnimation.Greeting => StopScene.Greeting,
        StopAnimation.Hush => StopScene.Hush,
        StopAnimation.TearOff => StopScene.TearOff,
        _ => quickAlarm ? StopScene.Hush : StopScene.Greeting,
    };

    public static string TimeOfDay(int hour) => hour switch
    {
        < 12 => "morning",
        < 18 => "afternoon",
        _ => "evening",
    };

    /// <summary>
    /// The texts for a scene, now: the greeting and date, "Alarm off" with <paramref name="alarmLine"/>
    /// ("07:00 · Wake up"; the time alone when null), or today's page with the first event still to come.
    /// </summary>
    public StopTexts TextsFor(StopScene scene, string? alarmLine = null)
    {
        var zone = clock.LocalTimeZone;
        var now = clock.GetLocalNow();
        var culture = CultureInfo.CurrentCulture;
        var texts = new StopTexts { TimeOfDay = TimeOfDay(now.Hour) };
        return scene switch
        {
            StopScene.Greeting => texts with
            {
                Title = L[now.Hour switch { < 12 => "Greeting_Morning", < 18 => "Greeting_Afternoon", _ => "Greeting_Evening" }],
                Sub = UiFormat.Capitalize(now.ToString("dddd d MMMM", culture)),
            },
            StopScene.Hush => texts with
            {
                Title = L["Stop_AlarmOff"],
                Sub = alarmLine ?? now.ToString("t", culture),
            },
            _ => texts with
            {
                Weekday = now.ToString("dddd", culture),
                Day = now.Day.ToString(culture),
                Month = UiFormat.Capitalize(now.ToString("MMMM", culture)),
                Note = FirstUp(now, zone) is { } e
                    ? L["Stop_FirstUp", string.IsNullOrWhiteSpace(e.Title) ? L["Event_NoTitle"] : e.Title, UiFormat.Time(e.Start, zone)]
                    : null,
            },
        };
    }

    /// <summary>Today's next timed event that hasn't ended (as Today's Next up: no cancelled ones or empty class blocks).</summary>
    private CalendarEvent? FirstUp(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!store.IsLoaded)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(now.DateTime);
        var end = CalendarStore.ToInstant(today.AddDays(1), zone);
        return store.EventsBetween(now, end, zone)
            .Where(e => !e.IsAllDay && e.Status != EventStatus.Cancelled && e.End > now && e.Start < end)
            .Where(e => !(store.GetSource(e.SourceId)?.Preset == SourcePreset.HogeschoolRotterdam && e.Location.Kind == LocationKind.None))
            .OrderBy(e => e.Start)
            .FirstOrDefault();
    }

    public StopPlay Play(StopScene scene, StopTexts texts, string? bellSelector = null, Action? covered = null, Action? done = null)
    {
        var play = new StopPlay(++_next, scene, texts, bellSelector, covered, done);
        Current = play;
        Changed?.Invoke();
        return play;
    }

    /// <summary>Takes the overlay away at once (a new ring started under it). Its callbacks don't run.</summary>
    public void Cancel()
    {
        if (Current is null)
        {
            return;
        }

        Current = null;
        Changed?.Invoke();
    }

    /// <summary>From the overlay: the screen is covered.</summary>
    public void ReportCovered(int id)
    {
        if (Current is { } play && play.Id == id && _covered != id)
        {
            _covered = id;
            play.Covered?.Invoke();
        }
    }

    /// <summary>From the overlay: it has faded out (or was tapped away).</summary>
    public void ReportDone(int id)
    {
        if (Current is not { } play || play.Id != id)
        {
            return;
        }

        Current = null;
        Changed?.Invoke();
        play.Done?.Invoke();
    }

    private async Task<bool> ReducedMotionAsync()
    {
        try
        {
            return await ui.InvokeAsync<bool>("prefersReducedMotion");
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static StopAnimation Parse(string? value) =>
        Enum.TryParse<StopAnimation>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : StopAnimation.Automatic;
}
