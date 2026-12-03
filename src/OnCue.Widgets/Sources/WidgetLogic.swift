// What the widgets show at a given moment: a port of WidgetView (OnCue.Core/Widgets/WidgetSnapshotBuilder.cs), kept
// line for line so both phones agree. Everything here is worked out from the snapshot's absolute times when the
// widget is drawn. Foundation only (build.sh runs it on the Mac against the fixture).
import Foundation

enum WidgetKind {
    static let upNext = "OnCueUpNext"
    static let alarm = "OnCueAlarm"
    static let tasks = "OnCueTasks"
}

enum AppLink {
    static let today = "oncue://open/today"
    static let alarms = "oncue://open/alarms"
    static let quickCapture = "oncue://open/plan/add"

    /// Uri.EscapeDataString's set: event ids hold the calendar id and the UID.
    private static let unreserved = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")

    static func event(_ id: String) -> URL {
        URL(string: "oncue://open/event/\(id.addingPercentEncoding(withAllowedCharacters: unreserved) ?? "")")!
    }

    static func task(_ id: String) -> URL { URL(string: "oncue://open/task/\(id)")! }

    static func url(_ link: String) -> URL { URL(string: link) ?? URL(string: today)! }
}

/// "{0} skipped" → "Tuesday skipped".
func fill(_ template: String, _ args: String...) -> String {
    var out = template
    for (i, arg) in args.enumerated() {
        out = out.replacingOccurrences(of: "{\(i)}", with: arg)
    }
    return out
}

extension WidgetSnapshot {
    /// The event going on now, else the next one (timed events).
    func upNext(_ now: Int64) -> WidgetEvent? {
        events.filter { !$0.allDay && $0.end > now }.sorted { $0.start < $1.start }.first
    }

    func today(_ now: Int64) -> WidgetDay? { days.first { $0.start <= now && now < $0.end } }

    /// Today's timed events after `current`.
    func laterToday(_ now: Int64, after current: WidgetEvent?, max: Int) -> [WidgetEvent] {
        guard let day = today(now) else { return [] }
        return Array(events.filter { !$0.allDay && $0.end > now && $0 != current && $0.day == day.date }
            .sorted { $0.start < $1.start }.prefix(max))
    }

    /// The rest of today, all-day events first.
    func agenda(_ now: Int64, max: Int) -> [WidgetEvent] {
        guard let day = today(now) else { return [] }
        return Array(events.filter { $0.day == day.date && $0.end > now }
            .sorted { ($0.allDay ? 0 : 1, $0.start) < ($1.allDay ? 0 : 1, $1.start) }.prefix(max))
    }

    /// The next timed events of `next`'s day (after the last one today).
    func laterOn(_ next: WidgetEvent, max: Int) -> [WidgetEvent] {
        Array(events.filter { $0.day == next.day && $0 != next && !$0.allDay }.sorted { $0.start < $1.start }.prefix(max))
    }

    func nothingMoreToday(_ now: Int64, next: WidgetEvent?) -> Bool {
        guard let day = today(now), let next else { return true }
        return next.day != day.date
    }

    /// "Now · until 10:30" or "in 25 min" / "in 1 h 30 min" (5-minute steps beyond the hour); "" beyond a day.
    func when(_ e: WidgetEvent, _ now: Int64) -> String {
        if e.start <= now { return fill(texts.nowUntil, e.endTime) }
        var minutes = Int((Double(e.start - now) / 60).rounded(.up))
        if minutes >= 24 * 60 { return "" }
        if minutes > 60 { minutes = (minutes + 4) / 5 * 5 }
        let h = minutes / 60, m = minutes % 60
        let span = h == 0 ? fill(texts.minutes, String(m))
            : m == 0 ? fill(texts.hours, String(h))
            : "\(fill(texts.hours, String(h))) \(fill(texts.minutes, String(m)))"
        return fill(texts.inTime, span)
    }

    func nextAlarm(_ now: Int64) -> WidgetRing? { alarms.first { $0.at > now } }

    func isStale(_ now: Int64) -> Bool { now - writtenAt > 24 * 3600 }

    func dayOf(_ date: String) -> String { days.first { $0.date == date }?.label ?? date }

    /// Today/Tomorrow from the day `now` falls in, else the word written with the snapshot (a weekday then).
    func dayLabel(_ date: String, written: String, _ now: Int64) -> String {
        guard let day = today(now), let index = days.firstIndex(of: day) else { return written }
        if date == day.date { return texts.today }
        if index + 1 < days.count, date == days[index + 1].date { return texts.tomorrow }
        if index + 1 == days.count, let next = Self.dayAfter(day.date), date == next { return texts.tomorrow }
        return written
    }

    func skipText(_ skip: WidgetSkip, _ now: Int64) -> String {
        fill(texts.skipped, dayLabel(skip.date, written: skip.day, now))
    }

    /// The first skipped day that hasn't passed.
    func nextSkip(_ now: Int64) -> WidgetSkip? {
        guard let day = today(now) else { return skipped.first }
        return skipped.first { $0.date >= day.date }
    }

    func taskCount() -> String {
        tasks.todayTotal == 1 ? texts.taskToday : fill(texts.tasksToday, String(tasks.todayTotal))
    }

    /// When the widget next needs redrawing: the next boundary, every minute in the hour before the next event,
    /// every 5 minutes before that (up to a day ahead). Nil when nothing changes any more.
    func nextRefresh(_ now: Int64) -> Int64? {
        var next = boundaries.filter { $0 > now }.min()
        if let e = upNext(now), e.start > now, e.start - now < 24 * 3600 {
            let step: Int64 = e.start - now <= 3600 ? 60 : 300
            let tick = (now / step + 1) * step
            next = min(next ?? tick, tick)
        }
        return next
    }

    private static func dayAfter(_ date: String) -> String? {
        let f = DateFormatter()
        f.calendar = Calendar(identifier: .gregorian)
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = TimeZone(identifier: "UTC")
        f.dateFormat = "yyyy-MM-dd"
        guard let d = f.date(from: date) else { return nil }
        return f.string(from: d.addingTimeInterval(24 * 3600))
    }
}
