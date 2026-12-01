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
[JsonSerializable(typeof(OnCue.Core.WakeUp.WakeUpSettings))]
public sealed partial class CoreJson : JsonSerializerContext;
