using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using OnCue.Core.Alarms;
using OnCue.Core.Reminders;
using OnCue.Core.WakeUp;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>
/// The texts Core services put into notifications and alarms, filled from Strings.resx in the current language.
/// Set when the services are built and again after a language change (<see cref="ApplyTo"/>).
/// </summary>
public static class LocalizedTexts
{
    public static AlarmStrings Alarms(IStringLocalizer<Strings> L) => new()
    {
        DefaultTitle = L["Alarm_DefaultTitle"],
        ChainBody = L["Alarm_ChainBody"],
        RingingBody = L["Alarm_RingingBody"],
        WakeUpTitle = L["WakeText_AlarmTitle"],
        CheckTitle = L["Check_Title"],
        CheckBody = L["Check_Body"],
        Culture = CultureInfo.CurrentCulture,
    };

    public static WakeUpStrings WakeUp(IStringLocalizer<Strings> L) => new()
    {
        MovedTodayTitle = L["WakeText_MovedToday"],
        MovedTomorrowTitle = L["WakeText_MovedTomorrow"],
        MovedBody = L["WakeText_MovedBody"],
        MovedBodyOne = L["WakeText_MovedBodyOne"],
        GoneTodayTitle = L["WakeText_GoneToday"],
        GoneTomorrowTitle = L["WakeText_GoneTomorrow"],
        GoneBody = L["WakeText_GoneBody"],
        Culture = CultureInfo.CurrentCulture,
    };

    public static ReminderStrings Reminders(IStringLocalizer<Strings> L) => ReminderTexts.From(L);

    public static OnCue.Core.Widgets.WidgetStrings Widgets(IStringLocalizer<Strings> L) => new()
    {
        Today = L["Day_Today"],
        Tomorrow = L["Day_Tomorrow"],
        NothingMoreToday = L["Widget_NothingMoreToday"],
        NothingPlanned = L["Widget_NothingPlanned"],
        NowUntil = L["Widget_NowUntil"],
        InTime = L["Widget_InTime"],
        Minutes = L["Widget_Minutes"],
        Hours = L["Widget_Hours"],
        AllDay = L["Event_AllDay"],
        TasksToday = L["Widget_TasksToday"],
        TaskToday = L["Widget_TaskToday"],
        More = L["Widget_More"],
        Anytime = L["Widget_Anytime"],
        NoAlarms = L["Widget_NoAlarms"],
        NoTasks = L["Widget_NoTasks"],
        AddCalendar = L["Widget_AddCalendar"],
        OpenOnce = L["Widget_OpenOnce"],
        Stale = L["Widget_Stale"],
        Skipped = L["Widget_Skipped"],
        DayStartsWith = L["Widget_DayStartsWith"],
        AddTask = L["Widget_AddTask"],
        NextAlarm = L["Widget_AlarmName"],
        UpNext = L["Widget_UpNextName"],
        Tasks = L["Widget_TasksName"],
    };

    /// <summary>Gives the (singleton) Core services their texts in the language that is now current.</summary>
    public static void ApplyTo(IServiceProvider services)
    {
        var L = services.GetRequiredService<IStringLocalizer<Strings>>();
        services.GetRequiredService<ReminderService>().Strings = Reminders(L);
        services.GetRequiredService<AlarmService>().Strings = Alarms(L);
        services.GetRequiredService<WakeUpService>().Strings = WakeUp(L);
        var widgets = services.GetRequiredService<OnCue.Core.Widgets.WidgetService>();
        widgets.Where = Reminders(L);
        widgets.Culture = CultureInfo.CurrentCulture;
        widgets.Texts = Widgets(L); // last: rebuilds
    }
}
