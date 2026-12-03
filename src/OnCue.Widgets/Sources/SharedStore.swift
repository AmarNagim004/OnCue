// The App Group the app and the widgets share (M25). Sideloading tools may rename the group, so it is looked up at
// run time in the same order as the app does (AppGroups.Candidates in C#): the groups in the signed profile
// (embedded.mobileprovision, the extension's own and then the app's), ALTAppGroups (AltStore), then
// "group.<the app's actual bundle id>", then "group.com.oncue.app". Only a container that exists is taken.
import Foundation

enum SharedStore {
    static let snapshotFile = "widgets.json"
    static let actionsFile = "actions.json"
    static let defaultGroup = "group.com.oncue.app"

    /// The containing app's bundle: two folders up from the extension (OnCue.app/PlugIns/OnCueWidgets.appex).
    private static var hostBundle: Bundle? {
        Bundle(url: Bundle.main.bundleURL.deletingLastPathComponent().deletingLastPathComponent())
    }

    static let container: URL? = {
        let bundles = [Bundle.main, hostBundle].compactMap { $0 }
        var candidates: [String] = bundles.flatMap(profileGroups)
        for bundle in bundles.reversed() {
            candidates += (bundle.object(forInfoDictionaryKey: "ALTAppGroups") as? [String]) ?? []
        }
        if let id = hostBundle?.bundleIdentifier { candidates.append("group.\(id)") }
        candidates.append(defaultGroup)
        var seen = Set<String>()
        for group in candidates.map({ $0.trimmingCharacters(in: .whitespaces) })
        where !group.isEmpty && !group.contains("*") && seen.insert(group).inserted {
            if let url = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: group),
               FileManager.default.fileExists(atPath: url.path) {
                return url
            }
        }
        return nil
    }()

    /// No shared container: the installer didn't grant the App Group, so the app can't hand the widgets anything.
    static var unreachable: Bool { container == nil }

    /// The App Groups in a bundle's signed profile: a signature envelope around an XML property list.
    private static func profileGroups(_ bundle: Bundle) -> [String] {
        guard let url = bundle.url(forResource: "embedded", withExtension: "mobileprovision"),
              let data = try? Data(contentsOf: url),
              let start = data.range(of: Data("<?xml".utf8)),
              let end = data.range(of: Data("</plist>".utf8), in: start.lowerBound..<data.endIndex),
              let plist = try? PropertyListSerialization.propertyList(from: data.subdata(in: start.lowerBound..<end.upperBound), format: nil),
              let entitlements = (plist as? [String: Any])?["Entitlements"] as? [String: Any] else { return [] }
        return entitlements["com.apple.security.application-groups"] as? [String] ?? []
    }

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
