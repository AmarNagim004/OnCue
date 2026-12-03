using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Text.Style;
using SizeF = Android.Util.SizeF;
using ComplexUnitType = Android.Util.ComplexUnitType;
using Android.Views;
using Android.Widget;
using OnCue.Core.Widgets;

namespace OnCue.Widgets;

/// <summary>
/// Draws the snapshot as RemoteViews (M25). Fixed rows added to a container, no collection adapters: one code path
/// for API 26–36, and every row its own PendingIntent. The relative texts ("in 25 min") are worked out here, at
/// draw time, from the snapshot's absolute times. Android 12+ gets one layout per size and picks; 8–11 gets the one
/// for the size the launcher reports.
/// </summary>
internal static class WidgetRenderer
{
    private const int MaxEventRows = 8;
    private const int MaxTaskRows = 18;

    private static readonly (WidgetKinds Kind, Type Provider)[] Providers =
    [
        (WidgetKinds.UpNext, typeof(UpNextWidget)),
        (WidgetKinds.Alarm, typeof(AlarmWidget)),
        (WidgetKinds.Tasks, typeof(TasksWidget)),
    ];

    /// <summary>The sizes (dp) Android 12+ chooses from: the largest that fits the widget is drawn.</summary>
    private static readonly Dictionary<WidgetKinds, (float W, float H)[]> Sizes = new()
    {
        [WidgetKinds.UpNext] = [(110, 110), (180, 180), (250, 110), (250, 180), (180, 260), (250, 260), (250, 380)],
        [WidgetKinds.Alarm] = [(110, 40), (110, 80), (110, 120), (180, 180)],
        [WidgetKinds.Tasks] = [(180, 110), (250, 110), (250, 180), (250, 260), (250, 380), (250, 500)],
    };

    public static bool AnyPlaced(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context);
        return manager is not null && Providers.Any(p => Ids(context, manager, p.Provider).Length > 0);
    }

    public static void UpdateAll(Context context, WidgetKinds kinds)
    {
        if (AppWidgetManager.GetInstance(context) is not { } manager)
        {
            return;
        }

        foreach (var (kind, provider) in Providers)
        {
            if (!kinds.HasFlag(kind))
            {
                continue;
            }

            foreach (var id in Ids(context, manager, provider))
            {
                Update(context, manager, kind, id);
            }
        }
    }

    public static void Update(Context context, AppWidgetManager manager, WidgetKinds kind, int id)
    {
        try
        {
            var snapshot = WidgetFile.Read(context);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            RemoteViews views;
            if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
            {
                var map = new Dictionary<SizeF, RemoteViews>();
                foreach (var (w, h) in Sizes[kind])
                {
                    map[new SizeF(w, h)] = Draw(context, kind, snapshot, now, w, h);
                }

                views = new RemoteViews(map);
            }
            else
            {
                var options = manager.GetAppWidgetOptions(id);
                var w = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0;
                var h = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
                var (dw, dh) = Sizes[kind][0];
                views = Draw(context, kind, snapshot, now, w > 0 ? w : dw, h > 0 ? h : dh);
            }

            manager.UpdateAppWidget(id, views);
        }
        catch (Exception)
        {
            // A widget that can't be drawn keeps what it showed; the next update tries again.
        }
    }

    private static int[] Ids(Context context, AppWidgetManager manager, Type provider) =>
        manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(provider))) ?? [];

    private static RemoteViews Draw(Context context, WidgetKinds kind, WidgetSnapshot? s, long now, float w, float h)
    {
        if (s is null || s.State == WidgetState.Loading)
        {
            var loading = new RemoteViews(context.PackageName, Resource.Layout.widget_loading);
            loading.SetOnClickPendingIntent(Android.Resource.Id.Background, Open(context, AppLink.Today));
            return loading;
        }

        return kind switch
        {
            WidgetKinds.UpNext => UpNext(context, s, now, w, h),
            WidgetKinds.Alarm => Alarm(context, s, now, h),
            _ => Tasks(context, s, now, h),
        };
    }

    // ---- Up next ------------------------------------------------------------------------------------------------

    private static RemoteViews UpNext(Context context, WidgetSnapshot s, long now, float w, float h)
    {
        var wide = w >= 240 && h < 170;
        var views = new RemoteViews(context.PackageName, wide ? Resource.Layout.widget_up_next_wide : Resource.Layout.widget_up_next);
        var t = s.Texts;
        views.SetOnClickPendingIntent(Android.Resource.Id.Background, Open(context, AppLink.Today));
        views.RemoveAllViews(Resource.Id.up_rows);

        var next = s.State == WidgetState.NoCalendars ? null : WidgetView.UpNext(s, now);
        if (next is null)
        {
            views.SetTextViewText(Resource.Id.up_header, t.UpNext);
            views.SetTextViewText(Resource.Id.up_when, "");
            views.SetTextViewText(Resource.Id.up_title, s.State == WidgetState.NoCalendars ? t.AddCalendar : t.NothingPlanned);
            views.SetViewVisibility(Resource.Id.up_bar, ViewStates.Invisible);
            views.SetViewVisibility(Resource.Id.up_time, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.up_alarm, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.up_where_row, ViewStates.Gone);
            Footer(views, s, now, h >= 250);
            return views;
        }

        var laterDay = WidgetView.NothingMoreToday(s, now, next);
        views.SetTextViewText(Resource.Id.up_header, laterDay ? t.NothingMoreToday : t.UpNext);
        views.SetTextViewText(Resource.Id.up_when, laterDay ? WidgetView.DayLabel(s, next.Day, WidgetView.DayOf(s, next.Day), now) : WidgetView.When(s, next, now));
        views.SetTextViewText(Resource.Id.up_title, next.Title);
        views.SetViewVisibility(Resource.Id.up_bar, ViewStates.Visible);
        views.SetInt(Resource.Id.up_bar, "setColorFilter", EventColor(context, next.Color));
        views.SetViewVisibility(Resource.Id.up_time, ViewStates.Visible);
        views.SetTextViewText(Resource.Id.up_time, next.Time);
        views.SetViewVisibility(Resource.Id.up_alarm, next.Alarm ? ViewStates.Visible : ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.up_where_row, next.Where.Length > 0 ? ViewStates.Visible : ViewStates.Gone);
        views.SetTextViewText(Resource.Id.up_where, next.Where);
        views.SetImageViewResource(Resource.Id.up_where_icon, next.Online ? Resource.Drawable.oc_widget_online : Resource.Drawable.oc_widget_pin);
        views.SetOnClickPendingIntent(Resource.Id.up_main, Open(context, AppLink.ForEvent(next.Id)));

        // The rest: today's next events (the next day's, after the last one today); small widgets show none.
        var rows = wide ? (h >= 140 ? 3 : 2) : h < 170 ? 0 : Math.Min(MaxEventRows, (int)((h - 150) / 38));
        if (rows > 0)
        {
            var more = laterDay
                ? s.Events.Where(e => e.Day == next.Day && e != next && !e.AllDay).OrderBy(e => e.Start).Take(rows).ToList()
                : rows >= 4
                    ? WidgetView.Agenda(s, now, rows + 1).Where(e => e != next).Take(rows).ToList()
                    : WidgetView.LaterToday(s, now, next, rows);
            foreach (var e in more)
            {
                var row = new RemoteViews(context.PackageName, Resource.Layout.widget_event_row);
                row.SetTextViewText(Resource.Id.row_title, e.Title);
                row.SetTextViewText(Resource.Id.row_detail, e.Where.Length > 0 ? $"{e.Time} · {e.Where}" : e.Time);
                row.SetInt(Resource.Id.row_bar, "setColorFilter", EventColor(context, e.Color));
                row.SetOnClickPendingIntent(Resource.Id.row, Open(context, AppLink.ForEvent(e.Id)));
                views.AddView(Resource.Id.up_rows, row);
            }
        }

        Footer(views, s, now, !wide && h >= 250);
        return views;
    }

    /// <summary>"Open OnCue to update" when stale; on the large widget otherwise "3 tasks today".</summary>
    private static void Footer(RemoteViews views, WidgetSnapshot s, long now, bool tasks)
    {
        var t = s.Texts;
        var text = WidgetView.IsStale(s, now) ? t.Stale
            : tasks && s.Tasks.TodayTotal > 0 ? TaskCount(s)
            : "";
        views.SetTextViewText(Resource.Id.up_footer, text);
        views.SetViewVisibility(Resource.Id.up_footer, text.Length > 0 ? ViewStates.Visible : ViewStates.Gone);
    }

    private static string TaskCount(WidgetSnapshot s) => s.Tasks.TodayTotal == 1
        ? s.Texts.TaskToday
        : string.Format(Culture(s), s.Texts.TasksToday, s.Tasks.TodayTotal);

    // ---- Next alarm ---------------------------------------------------------------------------------------------

    private static RemoteViews Alarm(Context context, WidgetSnapshot s, long now, float h)
    {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_alarm);
        var t = s.Texts;
        var ring = WidgetView.NextAlarm(s, now);
        views.SetOnClickPendingIntent(Android.Resource.Id.Background, Open(context, ring?.Link ?? AppLink.Alarms));
        var tall = h >= 100;
        if (ring is null)
        {
            views.SetImageViewResource(Resource.Id.alarm_icon, Resource.Drawable.oc_widget_alarm_off);
            views.SetTextViewText(Resource.Id.alarm_day, t.NextAlarm);
            views.SetTextViewText(Resource.Id.alarm_time, t.NoAlarms);
            views.SetTextViewTextSize(Resource.Id.alarm_time, (int)ComplexUnitType.Sp, 17);
            views.SetViewVisibility(Resource.Id.alarm_title, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.alarm_series, ViewStates.Gone);
        }
        else
        {
            views.SetImageViewResource(Resource.Id.alarm_icon, Resource.Drawable.oc_widget_alarm);
            views.SetTextViewText(Resource.Id.alarm_day, WidgetView.DayLabel(s, ring.Date, ring.Day, now));
            views.SetTextViewText(Resource.Id.alarm_time, ring.Time);
            views.SetTextViewTextSize(Resource.Id.alarm_time, (int)ComplexUnitType.Sp, h < 70 ? 26 : 36);
            views.SetTextViewText(Resource.Id.alarm_title, ring.Title);
            views.SetViewVisibility(Resource.Id.alarm_title, h >= 70 && ring.Title.Length > 0 ? ViewStates.Visible : ViewStates.Gone);
            var series = string.Join(" · ", ring.Series);
            views.SetTextViewText(Resource.Id.alarm_series, series);
            views.SetViewVisibility(Resource.Id.alarm_series, tall && series.Length > 0 ? ViewStates.Visible : ViewStates.Gone);
        }

        var today = WidgetView.Today(s, now)?.Date;
        var skip = s.Skipped.FirstOrDefault(k => today is null || string.CompareOrdinal(k.Date, today) >= 0);
        var skipped = skip is null ? "" : WidgetView.SkipText(s, skip, now);
        views.SetTextViewText(Resource.Id.alarm_skipped, skipped);
        views.SetViewVisibility(Resource.Id.alarm_skipped, tall && skipped.Length > 0 ? ViewStates.Visible : ViewStates.Gone);

        var stale = WidgetView.IsStale(s, now);
        views.SetTextViewText(Resource.Id.alarm_stale, stale ? t.Stale : "");
        views.SetViewVisibility(Resource.Id.alarm_stale, tall && stale ? ViewStates.Visible : ViewStates.Gone);
        return views;
    }

    // ---- Tasks --------------------------------------------------------------------------------------------------

    private static RemoteViews Tasks(Context context, WidgetSnapshot s, long now, float h)
    {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_tasks);
        var t = s.Texts;
        var tasks = s.Tasks;
        views.SetOnClickPendingIntent(Android.Resource.Id.Background, Open(context, AppLink.Today));
        views.SetTextViewText(Resource.Id.tasks_header, tasks.TodayTotal > 0 ? TaskCount(s) : t.Tasks);
        views.SetOnClickPendingIntent(Resource.Id.tasks_add, Open(context, AppLink.QuickCapture));
        views.SetContentDescription(Resource.Id.tasks_add, t.AddTask);
        views.RemoveAllViews(Resource.Id.tasks_rows);

        // Rows of 36dp under a 32dp header; a section line takes about two thirds of one.
        var budget = Math.Clamp((int)((h - 60) / 36), 1, MaxTaskRows);
        if (tasks.Today.Count == 0 && tasks.Anytime.Count == 0)
        {
            views.AddView(Resource.Id.tasks_rows, Section(context, t.NoTasks));
        }

        var shownToday = 0;
        foreach (var task in tasks.Today.Take(budget))
        {
            views.AddView(Resource.Id.tasks_rows, TaskRow(context, task));
            shownToday++;
        }

        budget -= shownToday;
        var hiddenToday = tasks.TodayTotal - shownToday;
        if (hiddenToday > 0)
        {
            views.AddView(Resource.Id.tasks_rows, Section(context, string.Format(Culture(s), t.More, hiddenToday)));
            budget--;
        }

        if (tasks.Anytime.Count > 0 && budget >= 2)
        {
            views.AddView(Resource.Id.tasks_rows, Section(context, t.Anytime));
            budget--;
            var shown = 0;
            foreach (var task in tasks.Anytime.Take(budget))
            {
                views.AddView(Resource.Id.tasks_rows, TaskRow(context, task));
                shown++;
            }

            if (tasks.AnytimeTotal - shown > 0 && budget - shown > 0)
            {
                views.AddView(Resource.Id.tasks_rows, Section(context, string.Format(Culture(s), t.More, tasks.AnytimeTotal - shown)));
            }
        }

        var stale = WidgetView.IsStale(s, now);
        views.SetTextViewText(Resource.Id.tasks_footer, stale ? t.Stale : "");
        views.SetViewVisibility(Resource.Id.tasks_footer, stale ? ViewStates.Visible : ViewStates.Gone);
        return views;
    }

    private static RemoteViews TaskRow(Context context, WidgetTask task)
    {
        var done = WidgetFile.Ticks.TryGetValue(task.Id, out var ticked) ? ticked : task.Done;
        var row = new RemoteViews(context.PackageName, Resource.Layout.widget_task_row);
        if (done)
        {
            var title = new SpannableString(task.Title);
            title.SetSpan(new StrikethroughSpan(), 0, task.Title.Length, SpanTypes.ExclusiveExclusive);
            row.SetTextViewText(Resource.Id.task_title, title);
            row.SetImageViewResource(Resource.Id.task_check, Resource.Drawable.oc_widget_task_done);
        }
        else
        {
            row.SetTextViewText(Resource.Id.task_title, task.Title);
            row.SetImageViewResource(Resource.Id.task_check, Resource.Drawable.oc_widget_task_open);
            if (task.Color is { } color)
            {
                row.SetInt(Resource.Id.task_check, "setColorFilter", EventColor(context, color));
            }
        }

        row.SetTextViewText(Resource.Id.task_time, task.Time ?? "");
        row.SetViewVisibility(Resource.Id.task_time, task.Time is null ? ViewStates.Gone : ViewStates.Visible);
        row.SetContentDescription(Resource.Id.task_check, task.Title);
        row.SetOnClickPendingIntent(Resource.Id.task_check, PendingIntent.GetBroadcast(context, 0,
            WidgetActionReceiver.ToggleIntent(context, task.Id, !done), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!);
        row.SetOnClickPendingIntent(Resource.Id.task, Open(context, AppLink.ForTask(Guid.Parse(task.Id))));
        return row;
    }

    private static RemoteViews Section(Context context, string text)
    {
        var section = new RemoteViews(context.PackageName, Resource.Layout.widget_section);
        section.SetTextViewText(Resource.Id.section, text);
        return section;
    }

    // ---- shared -------------------------------------------------------------------------------------------------

    /// <summary>Opens OnCue at <paramref name="link"/>; links differ in their data, so one request code serves all.</summary>
    private static PendingIntent Open(Context context, string link) =>
        PendingIntent.GetActivity(context, 0, MainActivity.LinkIntent(context, link),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

    /// <summary>The calendar colour (the same in light and dark).</summary>
    private static int EventColor(Context context, string key)
    {
        var id = key switch
        {
            "coral" => Resource.Color.oncue_event_coral,
            "amber" => Resource.Color.oncue_event_amber,
            "green" => Resource.Color.oncue_event_green,
            "teal" => Resource.Color.oncue_event_teal,
            "sky" => Resource.Color.oncue_event_sky,
            "violet" => Resource.Color.oncue_event_violet,
            "rose" => Resource.Color.oncue_event_rose,
            _ => Resource.Color.oncue_event_iris,
        };
        return AndroidX.Core.Content.ContextCompat.GetColor(context, id);
    }

    private static System.Globalization.CultureInfo Culture(WidgetSnapshot s)
    {
        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(s.Culture);
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return System.Globalization.CultureInfo.InvariantCulture;
        }
    }
}
