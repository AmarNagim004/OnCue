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

    /// <summary>Gives the (singleton) Core services their texts in the language that is now current.</summary>
    public static void ApplyTo(IServiceProvider services)
    {
        var L = services.GetRequiredService<IStringLocalizer<Strings>>();
        services.GetRequiredService<ReminderService>().Strings = Reminders(L);
        services.GetRequiredService<AlarmService>().Strings = Alarms(L);
        services.GetRequiredService<WakeUpService>().Strings = WakeUp(L);
    }
}
