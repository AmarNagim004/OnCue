using System.Text.Json.Serialization;
using OnCue.Core.Calendars;

namespace OnCue.Core.Storage;

/// <summary>Source-generated JSON for everything we persist (trim- and AOT-safe, fast in WebAssembly).</summary>
[JsonSourceGenerationOptions(
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CalendarSource))]
[JsonSerializable(typeof(CalendarEvent))]
[JsonSerializable(typeof(EventOverlay))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(OnCue.Core.Calendars.Manual.ManualEvent))]
[JsonSerializable(typeof(SeriesOverlay))]
[JsonSerializable(typeof(OnCue.Core.Calendars.Manual.WorkSchedule))]
[JsonSerializable(typeof(OnCue.Core.Reminders.ReminderState))]
[JsonSerializable(typeof(OnCue.Core.Alarms.Alarm))]
[JsonSerializable(typeof(OnCue.Core.Alarms.AlarmRuntime))]
[JsonSerializable(typeof(OnCue.Core.Alarms.RingRouteLog))]
[JsonSerializable(typeof(OnCue.Core.Alarms.CustomSound))]
[JsonSerializable(typeof(OnCue.Core.WakeUp.WakeUpSettings))]
[JsonSerializable(typeof(OnCue.Core.Planner.PlanTask))]
[JsonSerializable(typeof(OnCue.Core.Planner.PlanProject))]
[JsonSerializable(typeof(OnCue.Core.Planner.PlanNote))]
[JsonSerializable(typeof(OnCue.Core.Planner.Routine))]
[JsonSerializable(typeof(OnCue.Core.Planner.RoutineDay))]
[JsonSerializable(typeof(OnCue.Core.Planner.Sprint))]
[JsonSerializable(typeof(OnCue.Core.Widgets.WidgetSnapshot))]
[JsonSerializable(typeof(List<OnCue.Core.Widgets.WidgetAction>))]
public sealed partial class CoreJson : JsonSerializerContext;
