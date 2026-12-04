// The App Group the app and the widgets share (M25, M26). Sideloading tools may rename the group, so it is looked up at
// run time in the same order as the app does (AppGroups.Candidates in C#, with the profiles swapped): a group in both
// signed profiles first (embedded.mobileprovision of the extension and of the app; with more than one group each
// side would otherwise take its own first one), the rest of the extension's own profile, the app's, ALTAppGroups
// (AltStore), "group.<the app's actual bundle id>", then "group.com.oncue.app". A group from the extension's own
// profile is used even when its folder doesn't exist yet (it is created); any other only when its folder exists.
import Foundation

enum SharedStore {
    static let snapshotFile = "widgets.json"
    static let actionsFile = "actions.json"
    static let defaultGroup = "group.com.oncue.app"

    /// Why the widget has no data from OnCue, when opening OnCue won't fix it (M26: the widget names the case).
    enum Problem {
        /// The extension's profile grants no App Group: the installer signed the widgets without one.
        case noGroup
        /// The extension has a group, but not the one OnCue writes to.
        case otherGroup
        /// No group could be reached, and there is no profile to say why.
        case unreachable
    }

    /// The containing app's bundle: two folders up from the extension (OnCue.app/PlugIns/OnCueWidgets.appex).
    private static var hostBundle: Bundle? {
        Bundle(url: Bundle.main.bundleURL.deletingLastPathComponent().deletingLastPathComponent())
    }

    /// The groups in the extension's own profile and in the app's; nil when that bundle has no profile.
    static let ownGroups: [String]? = profileGroups(Bundle.main)
    static let appGroups: [String]? = hostBundle.flatMap(profileGroups)

    static let chosen: (group: String, url: URL)? = {
        let trim: (String) -> String = { $0.trimmingCharacters(in: .whitespaces) }
        let own = (ownGroups ?? []).map(trim)
        let app = (appGroups ?? []).map(trim)
        var candidates = own.filter { app.contains($0) } + own + app
        for bundle in [Bundle.main, hostBundle].compactMap({ $0 }).reversed() {
            candidates += (bundle.object(forInfoDictionaryKey: "ALTAppGroups") as? [String]) ?? []
        }
        if let id = hostBundle?.bundleIdentifier { candidates.append("group.\(id)") }
        candidates.append(defaultGroup)
        var seen = Set<String>()
        let files = FileManager.default
        for group in candidates.map(trim) where !group.isEmpty && !group.contains("*") && seen.insert(group).inserted {
            guard let url = files.containerURL(forSecurityApplicationGroupIdentifier: group) else { continue }
            if own.contains(group) {
                // Granted to the widgets themselves: the folder may only appear once someone writes to it.
                try? files.createDirectory(at: url, withIntermediateDirectories: true)
            }
            if files.fileExists(atPath: url.path) {
                return (group, url)
            }
        }
        return nil
    }()

    static var container: URL? { chosen?.url }

    /// No shared container: the installer didn't grant the App Group, so the app can't hand the widgets anything.
    static var unreachable: Bool { container == nil }

    /// What to say instead of "Open OnCue once", or nil when OnCue just hasn't written a snapshot yet.
    static var problem: Problem? {
        guard let chosen else {
            return ownGroups?.isEmpty == true ? .noGroup : .unreachable
        }
        if load() == nil, let app = appGroups, !app.contains(chosen.group) {
            return .otherGroup
        }
        return nil
    }

    /// The App Groups in a bundle's signed profile (a signature envelope around an XML property list); nil when
    /// the bundle has no profile at all.
    private static func profileGroups(_ bundle: Bundle) -> [String]? {
        guard let url = bundle.url(forResource: "embedded", withExtension: "mobileprovision"),
              let data = try? Data(contentsOf: url) else { return nil }
        guard let start = data.range(of: Data("<?xml".utf8)),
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
