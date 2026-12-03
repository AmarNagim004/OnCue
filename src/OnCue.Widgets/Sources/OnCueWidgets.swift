// OnCue's home-screen and lock-screen widgets (M25): Up next, Next alarm and Tasks. The size decides how much each
// one shows, so the gallery stays short. The names and descriptions are Localizable.strings (gallery strings,
// generated from Strings.resx); everything inside a widget comes from the snapshot, in OnCue's own language.
import SwiftUI
import WidgetKit

@main
struct OnCueWidgetBundle: WidgetBundle {
    var body: some Widget {
        UpNextWidget()
        AlarmWidget()
        TasksWidget()
    }
}

struct UpNextWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: WidgetKind.upNext, provider: SnapshotProvider()) { entry in
            UpNextView(entry: entry).environment(\.locale, Locale(identifier: entry.snapshot?.culture ?? "en"))
        }
        .configurationDisplayName("Widget_UpNextName")
        .description("Widget_UpNextDescription")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge, .accessoryRectangular, .accessoryInline])
    }
}

struct AlarmWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: WidgetKind.alarm, provider: SnapshotProvider()) { entry in
            AlarmView(entry: entry).environment(\.locale, Locale(identifier: entry.snapshot?.culture ?? "en"))
        }
        .configurationDisplayName("Widget_AlarmName")
        .description("Widget_AlarmDescription")
        .supportedFamilies([.systemSmall, .accessoryCircular, .accessoryRectangular, .accessoryInline])
    }
}

struct TasksWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: WidgetKind.tasks, provider: SnapshotProvider()) { entry in
            TasksView(entry: entry).environment(\.locale, Locale(identifier: entry.snapshot?.culture ?? "en"))
        }
        .configurationDisplayName("Widget_TasksName")
        .description("Widget_TasksDescription")
        .supportedFamilies([.systemMedium, .systemLarge])
    }
}
