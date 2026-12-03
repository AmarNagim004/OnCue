// The widgets' snapshot (M25, DECISIONS §33): a Codable mirror of OnCue.Core/Widgets/WidgetSnapshot.cs.
// The app writes it as widgets.json in the App Group; instants are Unix seconds. Fixtures/snapshot.json is the
// contract (written by the C# tests, decoded by build.sh's check). Foundation only: build.sh compiles this file for
// the Mac too, to decode the fixture.
import Foundation

struct WidgetSnapshot: Codable {
    var version: Int
    var writtenAt: Int64
    var culture: String
    var timeZone: String
    var clock24h: Bool
    var state: String
    var texts: WidgetStrings
    var days: [WidgetDay]
    var events: [WidgetEvent]
    var alarms: [WidgetRing]
    var skipped: [WidgetSkip]
    var tasks: WidgetTasks
    var boundaries: [Int64]

    var isLoading: Bool { state == "Loading" }
    var hasNoCalendars: Bool { state == "NoCalendars" }
}

struct WidgetDay: Codable, Equatable {
    var date: String
    var label: String
    var start: Int64
    var end: Int64
}

struct WidgetEvent: Codable, Equatable, Identifiable {
    var id: String
    var title: String
    var start: Int64
    var end: Int64
    var allDay: Bool
    var day: String
    var color: String
    var time: String
    var startTime: String
    var endTime: String
    var `where`: String
    var online: Bool
    var alarm: Bool
}

struct WidgetRing: Codable, Equatable {
    var alarmId: String
    var at: Int64
    var time: String
    var day: String
    var date: String
    var title: String
    var wakeUp: Bool
    var series: [String]
    var link: String
}

struct WidgetSkip: Codable, Equatable {
    var date: String
    var day: String
}

struct WidgetTask: Codable, Equatable, Identifiable {
    var id: String
    var title: String
    var color: String?
    var time: String?
    var done: Bool
}

struct WidgetTasks: Codable {
    var today: [WidgetTask]
    var anytime: [WidgetTask]
    var todayTotal: Int
    var anytimeTotal: Int
}

struct WidgetStrings: Codable {
    var today: String
    var tomorrow: String
    var nothingMoreToday: String
    var nothingPlanned: String
    var nowUntil: String
    var inTime: String
    var minutes: String
    var hours: String
    var allDay: String
    var tasksToday: String
    var taskToday: String
    var more: String
    var anytime: String
    var noAlarms: String
    var noTasks: String
    var addCalendar: String
    var openOnce: String
    var stale: String
    var skipped: String
    var dayStartsWith: String
    var addTask: String
    var nextAlarm: String
    var upNext: String
    var tasks: String
}

/// A task ticked in the widget, queued in actions.json until OnCue opens (WidgetAction in C#).
struct WidgetAction: Codable {
    var taskId: String
    var done: Bool
    var at: Int64
}

extension WidgetSnapshot {
    static func decode(_ data: Data) -> WidgetSnapshot? {
        guard let snapshot = try? JSONDecoder().decode(WidgetSnapshot.self, from: data),
              snapshot.version == 1 else { return nil }
        return snapshot
    }
}
