// The three widgets' views per size (M25). Brand surfaces (Paper / Midnight), Cue Orange accents and Midnight on
// orange; OnCue's own icons from the icon pack (Assets.xcassets, template images). Titles are privacy sensitive,
// so they're hidden on a locked phone.
import SwiftUI
import UIKit
import WidgetKit

extension Color {
    init(light: Color, dark: Color) {
        self.init(UIColor { $0.userInterfaceStyle == .dark ? UIColor(dark) : UIColor(light) })
    }

    static func event(_ key: String?) -> Color { Brand.events[key ?? ""] ?? Brand.events["iris"] ?? Brand.accent }
}

/// An icon from OnCue's icon pack ("oc-alarm"), tinted like text.
struct OcIcon: View {
    let name: String
    var size: CGFloat = 14

    var body: some View {
        Image(name).renderingMode(.template).resizable().scaledToFit().frame(width: size, height: size).widgetAccentable()
    }
}

extension View {
    /// The widget's background; lock-screen widgets keep the system's.
    @ViewBuilder func widgetSurface(_ family: WidgetFamily) -> some View {
        switch family {
        case .accessoryCircular, .accessoryRectangular, .accessoryInline:
            containerBackground(for: .widget) { Color.clear }
        default:
            containerBackground(for: .widget) { Brand.bg }
        }
    }
}

/// "Open OnCue once": no snapshot yet. Otherwise what is in the way, when opening OnCue won't help (M26): the widgets
/// have no App Group, or not OnCue's ("Can't reach OnCue's data" when there's no profile to tell). Settings → About →
/// Widgets in the app shows the groups behind its i.
struct OpenOnceView: View {
    @Environment(\.widgetFamily) private var family

    var body: some View {
        VStack(spacing: 6) {
            OcIcon(name: "oc-calendar", size: 22)
            if family != .accessoryCircular {
                Text(LocalizedStringKey(message)).font(.footnote).multilineTextAlignment(.center)
            }
        }
        .foregroundStyle(Brand.muted)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .widgetURL(AppLink.url(AppLink.today))
    }

    private var message: String {
        switch SharedStore.problem {
        case .noGroup: return "Widget_NoGroup"
        case .otherGroup: return "Widget_OtherGroup"
        case .unreachable: return "Widget_NoAccess"
        case nil: return "Widget_OpenOnce"
        }
    }
}

struct StaleLine: View {
    let snapshot: WidgetSnapshot
    let now: Int64

    var body: some View {
        if snapshot.isStale(now) {
            Text(snapshot.texts.stale).font(.caption2).foregroundStyle(Brand.muted).lineLimit(1)
        }
    }
}

// MARK: - Up next

struct UpNextView: View {
    let entry: SnapshotEntry
    @Environment(\.widgetFamily) private var family

    var body: some View {
        Group {
            if let s = entry.snapshot, !s.isLoading {
                content(s)
            } else {
                OpenOnceView()
            }
        }
        .widgetSurface(family)
    }

    @ViewBuilder private func content(_ s: WidgetSnapshot) -> some View {
        let now = entry.now
        let next = s.hasNoCalendars ? nil : s.upNext(now)
        switch family {
        case .accessoryInline:
            if let next {
                Text(verbatim: next.where.isEmpty ? "\(next.startTime) \(next.title)" : "\(next.startTime) \(next.title) · \(next.where)")
                    .privacySensitive()
            } else {
                Text(s.hasNoCalendars ? s.texts.addCalendar : s.texts.nothingPlanned)
            }
        case .accessoryRectangular:
            VStack(alignment: .leading, spacing: 1) {
                if let next {
                    Text(when(s, next, now)).font(.caption).bold().widgetAccentable()
                    Text(next.title).font(.headline).lineLimit(1).privacySensitive()
                    if !next.where.isEmpty {
                        Text(next.where).font(.caption).lineLimit(1).privacySensitive()
                    }
                } else {
                    Text(s.texts.upNext).font(.caption).bold().widgetAccentable()
                    Text(s.hasNoCalendars ? s.texts.addCalendar : s.texts.nothingPlanned).font(.headline)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .widgetURL(next.map { AppLink.event($0.id) } ?? AppLink.url(AppLink.today))
        default:
            system(s, next, now)
        }
    }

    private func when(_ s: WidgetSnapshot, _ next: WidgetEvent, _ now: Int64) -> String {
        s.nothingMoreToday(now, next: next) ? "\(s.dayLabel(next.day, written: s.dayOf(next.day), now)) · \(next.startTime)" : s.when(next, now)
    }

    @ViewBuilder private func system(_ s: WidgetSnapshot, _ next: WidgetEvent?, _ now: Int64) -> some View {
        let laterDay = s.nothingMoreToday(now, next: next)
        let rows: [WidgetEvent] = {
            guard let next else { return [] }
            switch family {
            case .systemSmall: return []
            case .systemMedium: return laterDay ? s.laterOn(next, max: 3) : s.laterToday(now, after: next, max: 3)
            default: return laterDay ? s.laterOn(next, max: 7) : Array(s.agenda(now, max: 8).filter { $0 != next }.prefix(7))
            }
        }()

        let main = VStack(alignment: .leading, spacing: 3) {
            Text(next == nil || !laterDay ? s.texts.upNext : s.texts.nothingMoreToday)
                .font(.caption).bold().foregroundStyle(Brand.muted).lineLimit(1)
            if let next {
                Link(destination: AppLink.event(next.id)) {
                    HStack(alignment: .top, spacing: 8) {
                        RoundedRectangle(cornerRadius: 2).fill(Color.event(next.color)).frame(width: 4)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(when(s, next, now)).font(.footnote).bold().foregroundStyle(Brand.accentText).lineLimit(1)
                            Text(next.title).font(.system(.headline, design: .rounded)).foregroundStyle(Brand.text)
                                .lineLimit(2).privacySensitive()
                            HStack(spacing: 4) {
                                Text(next.time).font(.footnote).foregroundStyle(Brand.muted).lineLimit(1)
                                if next.alarm { OcIcon(name: "oc-alarm", size: 12).foregroundStyle(Brand.accentText) }
                            }
                            if !next.where.isEmpty {
                                HStack(spacing: 4) {
                                    OcIcon(name: next.online ? "oc-online" : "oc-pin", size: 12)
                                    Text(next.where).font(.footnote).lineLimit(1).privacySensitive()
                                }
                                .foregroundStyle(Brand.muted)
                            }
                        }
                    }
                    .fixedSize(horizontal: false, vertical: true)
                }
            } else {
                Text(s.hasNoCalendars ? s.texts.addCalendar : s.texts.nothingPlanned)
                    .font(.system(.headline, design: .rounded)).foregroundStyle(Brand.text)
            }
        }

        let list = VStack(alignment: .leading, spacing: 6) {
            ForEach(rows) { e in
                Link(destination: AppLink.event(e.id)) { EventRow(event: e) }
            }
        }

        VStack(alignment: .leading, spacing: 8) {
            if family == .systemMedium {
                HStack(alignment: .top, spacing: 12) {
                    main.frame(maxWidth: .infinity, alignment: .leading)
                    list.frame(maxWidth: .infinity, alignment: .leading)
                }
            } else {
                main
                list
            }
            Spacer(minLength: 0)
            if family == .systemLarge, !s.isStale(now), s.tasks.todayTotal > 0 {
                Text(s.taskCount()).font(.caption).foregroundStyle(Brand.muted)
            }
            StaleLine(snapshot: s, now: now)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .widgetURL(next.map { AppLink.event($0.id) } ?? AppLink.url(AppLink.today))
    }
}

struct EventRow: View {
    let event: WidgetEvent

    var body: some View {
        HStack(spacing: 8) {
            RoundedRectangle(cornerRadius: 1.5).fill(Color.event(event.color)).frame(width: 3)
            VStack(alignment: .leading, spacing: 0) {
                Text(event.title).font(.subheadline).foregroundStyle(Brand.text).lineLimit(1).privacySensitive()
                Text(verbatim: event.where.isEmpty ? event.time : "\(event.time) · \(event.where)")
                    .font(.caption).foregroundStyle(Brand.muted).lineLimit(1)
            }
        }
        .fixedSize(horizontal: false, vertical: true)
    }
}

// MARK: - Next alarm

struct AlarmView: View {
    let entry: SnapshotEntry
    @Environment(\.widgetFamily) private var family

    var body: some View {
        Group {
            if let s = entry.snapshot, !s.isLoading {
                content(s)
            } else {
                OpenOnceView()
            }
        }
        .widgetSurface(family)
    }

    @ViewBuilder private func content(_ s: WidgetSnapshot) -> some View {
        let now = entry.now
        let ring = s.nextAlarm(now)
        let link = AppLink.url(ring?.link ?? AppLink.alarms)
        switch family {
        case .accessoryCircular:
            VStack(spacing: 0) {
                OcIcon(name: ring == nil ? "oc-alarm-off" : "oc-alarm", size: 14)
                Text(ring?.time ?? "–").font(.system(.headline, design: .rounded)).minimumScaleFactor(0.6)
            }
            .widgetURL(link)
        case .accessoryInline:
            if let ring {
                Text(verbatim: "\(ring.time) · \(s.dayLabel(ring.date, written: ring.day, now))")
            } else {
                Text(s.texts.noAlarms)
            }
        case .accessoryRectangular:
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 4) {
                    OcIcon(name: ring == nil ? "oc-alarm-off" : "oc-alarm", size: 12)
                    Text(ring.map { s.dayLabel($0.date, written: $0.day, now) } ?? s.texts.nextAlarm).font(.caption).bold()
                }
                .widgetAccentable()
                Text(ring?.time ?? s.texts.noAlarms).font(.system(.title2, design: .rounded)).bold()
                if let ring, !ring.title.isEmpty {
                    Text(ring.title).font(.caption).lineLimit(1).privacySensitive()
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .widgetURL(link)
        default:
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 5) {
                    OcIcon(name: ring == nil ? "oc-alarm-off" : "oc-alarm", size: 14)
                    Text(ring.map { s.dayLabel($0.date, written: $0.day, now) } ?? s.texts.nextAlarm)
                        .font(.footnote).bold().lineLimit(1)
                }
                .foregroundStyle(Brand.accentText)
                if let ring {
                    Text(ring.time).font(.system(size: 40, weight: .semibold, design: .rounded)).foregroundStyle(Brand.text)
                        .minimumScaleFactor(0.6).lineLimit(1)
                    if !ring.title.isEmpty {
                        Text(ring.title).font(.caption).foregroundStyle(Brand.muted).lineLimit(2).privacySensitive()
                    }
                    if !ring.series.isEmpty {
                        Text(ring.series.joined(separator: " · ")).font(.caption2).foregroundStyle(Brand.text).lineLimit(1)
                    }
                } else {
                    Text(s.texts.noAlarms).font(.system(.headline, design: .rounded)).foregroundStyle(Brand.text)
                }
                Spacer(minLength: 0)
                if let skip = s.nextSkip(now) {
                    Text(s.skipText(skip, now)).font(.caption2).foregroundStyle(Brand.accentText).lineLimit(1)
                }
                StaleLine(snapshot: s, now: now)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .widgetURL(link)
        }
    }
}

// MARK: - Tasks

struct TasksView: View {
    let entry: SnapshotEntry
    @Environment(\.widgetFamily) private var family

    var body: some View {
        Group {
            if let s = entry.snapshot, !s.isLoading {
                content(s)
            } else {
                OpenOnceView()
            }
        }
        .widgetSurface(family)
    }

    @ViewBuilder private func content(_ s: WidgetSnapshot) -> some View {
        let budget = family == .systemLarge ? 10 : 3
        let today = Array(s.tasks.today.prefix(budget))
        let hiddenToday = s.tasks.todayTotal - today.count
        let left = budget - today.count - (hiddenToday > 0 ? 1 : 0)
        let anytime = left >= 2 ? Array(s.tasks.anytime.prefix(left - 1)) : []

        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Text(s.tasks.todayTotal > 0 ? s.taskCount() : s.texts.tasks)
                    .font(.system(.subheadline, design: .rounded)).bold().foregroundStyle(Brand.text).lineLimit(1)
                Spacer()
                Link(destination: AppLink.url(AppLink.quickCapture)) {
                    OcIcon(name: "oc-plus", size: 14)
                        .foregroundStyle(Brand.onAccent)
                        .frame(width: 28, height: 28)
                        .background(Circle().fill(Brand.accent))
                }
                .accessibilityLabel(s.texts.addTask)
            }
            if today.isEmpty && s.tasks.anytime.isEmpty {
                Text(s.texts.noTasks).font(.footnote).foregroundStyle(Brand.muted)
            }
            ForEach(today) { task in TaskRow(task: task, done: entry.isDone(task)) }
            if hiddenToday > 0 {
                Text(fill(s.texts.more, String(hiddenToday))).font(.caption).bold().foregroundStyle(Brand.muted)
            }
            if !anytime.isEmpty {
                Text(s.texts.anytime).font(.caption).bold().foregroundStyle(Brand.muted).padding(.top, 2)
                ForEach(anytime) { task in TaskRow(task: task, done: entry.isDone(task)) }
            }
            Spacer(minLength: 0)
            StaleLine(snapshot: s, now: entry.now)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .widgetURL(AppLink.url(AppLink.today))
    }
}

struct TaskRow: View {
    let task: WidgetTask
    let done: Bool

    var body: some View {
        HStack(spacing: 8) {
            Button(intent: ToggleTaskIntent(taskId: task.id, done: !done)) {
                ZStack {
                    if done {
                        Circle().fill(Brand.accent)
                        OcIcon(name: "oc-check", size: 11).foregroundStyle(Brand.onAccent)
                    } else {
                        Circle().strokeBorder(task.color == nil ? Brand.muted : Color.event(task.color), lineWidth: 1.6)
                    }
                }
                .frame(width: 20, height: 20)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(task.title)

            Link(destination: AppLink.task(task.id)) {
                HStack {
                    Text(task.title).font(.subheadline).strikethrough(done).foregroundStyle(done ? Brand.muted : Brand.text)
                        .lineLimit(1).privacySensitive()
                    Spacer(minLength: 4)
                    if let time = task.time {
                        Text(time).font(.caption).foregroundStyle(Brand.muted)
                    }
                }
            }
        }
    }
}
