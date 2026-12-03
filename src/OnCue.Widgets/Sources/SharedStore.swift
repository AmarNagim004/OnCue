// The App Group the app and the widgets share (M25). Sideloading tools may rename the group, so it is looked up at
// run time in the same order as the app does (IosWidgetHost.cs): ALTAppGroups in the app's Info.plist (AltStore),
// then "group.<the app's actual bundle id>", then "group.com.oncue.app".
import Foundation

enum SharedStore {
    static let snapshotFile = "widgets.json"
    static let actionsFile = "actions.json"

    /// The containing app's bundle: two folders up from the extension (OnCue.app/PlugIns/OnCueWidgets.appex).
    private static var hostBundle: Bundle? {
        Bundle(url: Bundle.main.bundleURL.deletingLastPathComponent().deletingLastPathComponent())
    }

    static let container: URL? = {
        var candidates: [String] = []
        for bundle in [hostBundle, Bundle.main].compactMap({ $0 }) {
            candidates += (bundle.object(forInfoDictionaryKey: "ALTAppGroups") as? [String]) ?? []
        }
        if let id = hostBundle?.bundleIdentifier { candidates.append("group.\(id)") }
        candidates.append("group.com.oncue.app")
        for group in candidates {
            if let url = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: group) {
                return url
            }
        }
        return nil
    }()

    static func load() -> WidgetSnapshot? {
        guard let url = container?.appendingPathComponent(snapshotFile),
              let data = try? Data(contentsOf: url) else { return nil }
        return WidgetSnapshot.decode(data)
    }

    /// Ticks not yet taken by the app (newest per task wins), drawn over the snapshot until OnCue opens.
    static func pendingTicks(after writtenAt: Int64) -> [String: Bool] {
        var ticks: [String: Bool] = [:]
        for action in actions().sorted(by: { $0.at < $1.at }) where action.at >= writtenAt {
            ticks[action.taskId] = action.done
        }
        return ticks
    }

    static func appendAction(taskId: String, done: Bool) {
        guard let url = container?.appendingPathComponent(actionsFile) else { return }
        var queue = actions()
        queue.append(WidgetAction(taskId: taskId, done: done, at: Int64(Date().timeIntervalSince1970)))
        guard let data = try? JSONEncoder().encode(queue) else { return }
        try? data.write(to: url, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
    }

    private static func actions() -> [WidgetAction] {
        guard let url = container?.appendingPathComponent(actionsFile),
              let data = try? Data(contentsOf: url) else { return [] }
        return (try? JSONDecoder().decode([WidgetAction].self, from: data)) ?? []
    }
}
