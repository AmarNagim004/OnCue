// One timeline for all three widgets: an entry at every moment the text changes (WidgetLogic.nextRefresh), so a
// countdown needs no reloads, then a reload after the last one (or in 6 hours).
import WidgetKit

struct SnapshotEntry: TimelineEntry {
    let date: Date
    let snapshot: WidgetSnapshot?
    let ticks: [String: Bool]

    var now: Int64 { Int64(date.timeIntervalSince1970) }

    func isDone(_ task: WidgetTask) -> Bool { ticks[task.id] ?? task.done }
}

struct SnapshotProvider: TimelineProvider {
    private static let maxEntries = 90
    private static let horizon: TimeInterval = 6 * 3600

    func placeholder(in context: Context) -> SnapshotEntry {
        SnapshotEntry(date: Date(), snapshot: nil, ticks: [:])
    }

    func getSnapshot(in context: Context, completion: @escaping (SnapshotEntry) -> Void) {
        completion(Self.entry(at: Date()))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<SnapshotEntry>) -> Void) {
        let start = Date()
        let first = Self.entry(at: start)
        guard let snapshot = first.snapshot else {
            completion(Timeline(entries: [first], policy: .after(start.addingTimeInterval(Self.horizon))))
            return
        }

        var entries = [first]
        var at = first.now
        let end = Int64(start.addingTimeInterval(Self.horizon).timeIntervalSince1970)
        while entries.count < Self.maxEntries, let next = snapshot.nextRefresh(at), next <= end {
            entries.append(SnapshotEntry(date: Date(timeIntervalSince1970: TimeInterval(next)), snapshot: snapshot, ticks: first.ticks))
            at = next
        }
        let reload = entries.count > 1 ? entries[entries.count - 1].date : start.addingTimeInterval(Self.horizon)
        completion(Timeline(entries: entries, policy: .after(reload)))
    }

    static func entry(at date: Date) -> SnapshotEntry {
        let snapshot = SharedStore.load()
        let ticks = snapshot.map { SharedStore.pendingTicks(after: $0.writtenAt) } ?? [:]
        return SnapshotEntry(date: date, snapshot: snapshot, ticks: ticks)
    }
}
