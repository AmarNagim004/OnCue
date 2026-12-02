using System.Globalization;
using Microsoft.Extensions.Localization;
using OnCue.Core;
using OnCue.Core.Reminders;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>Fills Core's notification templates from Strings.resx (so notification text is localised like the UI).</summary>
public static class ReminderTexts
{
    public static ReminderStrings From(IStringLocalizer<Strings> L) => new()
    {
        TitleNow = L["RemText_Now"],
        TitleIn = L["RemText_In"],
        TitleStarted = L["RemText_Started"],
        TitleAt = L["RemText_At"],
        TitleTomorrowAt = L["RemText_TomorrowAt"],
        TitleDayAt = L["RemText_DayAt"],
        TitleToday = L["RemText_Today"],
        TitleTomorrow = L["RemText_Tomorrow"],
        TitleOnDay = L["RemText_OnDay"],
        Minutes = L["Duration_Minutes"],
        Hours = L["Duration_Hours"],
        Floor = L["Room_Floor"],
        GroundFloor = L["Room_GroundFloor"],
        Or = L["Room_Or"],
        Online = L["Room_Online"],
        AllDay = L["Event_AllDay"],
        Task = L["Task_Title"],
        NudgeTitle = L["RemText_NudgeTitle"],
        NudgeBody = L["RemText_NudgeBody", AppInfo.Name],
        TestTitle = L["RemText_TestTitle"],
        TestBody = L["RemText_TestBody"],
        Culture = CultureInfo.CurrentCulture,
    };
}
