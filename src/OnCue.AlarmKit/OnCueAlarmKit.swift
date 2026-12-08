// OnCue's bridge to AlarmKit (iOS 26+). AlarmKit is a Swift-only API, so .NET can't bind it directly: this file is
// compiled into OnCueAlarmKit.xcframework (build.sh, run by CI on a Mac) and called from C# through plain C
// functions (Platforms/iOS/IosAlarmKit.cs). Everything crosses the boundary as C strings (JSON) and C callbacks.
//
// The app decides WHAT rings (Core's AlarmPlanner); this file only makes AlarmKit's list match it:
//   oncue_alarmkit_state         -1 = no AlarmKit (iOS < 26), 0 = not asked, 1 = denied, 2 = allowed
//   oncue_alarmkit_request       asks for permission; callback(context, state)
//   oncue_alarmkit_sync          JSON { tint, ink, stop, snooze, open, alarms: [{ id, at, title, sound, snooze, opens }] };
//                                cancels alarms not in the list (never one that is ringing or snoozed), schedules
//                                the new ones; callback(context, failures, lastError)
//   oncue_alarmkit_stop_alerting stops every alarm that is ringing (the app's own ringing screen takes over)
//   oncue_alarmkit_observe       callback(comma-separated ids) whenever the set of ringing alarms changes
//   oncue_widgets_reload         reloads one home-screen widget kind after the app wrote a new snapshot (M25;
//                                WidgetKit isn't bound in .NET, so it rides along in this bridge)
//
// M26 (DECISIONS §34): an alarm with "opens" (every alarm, as Alarmy does) gets OpenOnCueIntent as its stop intent,
// and without snooze "Open OnCue" (the same intent) as its second button: stopping the system alarm opens OnCue on the
// ringing screen. The intent leaves a note in UserDefaults ("oncue_open_intent") so OnCue can tell that it ran.
// iOS only knows the intent through Metadata.appintents in OnCue.app, which build.sh makes with Xcode (a stub app
// target of this same module, see IntentsStub/); the app only sends "opens" when that metadata is in its bundle.
// Without it the follow-up alarms still enforce the mission (DECISIONS §17).

import Foundation
import WidgetKit

#if canImport(AlarmKit)
import ActivityKit
import AlarmKit
import AppIntents
import SwiftUI
#endif

public typealias OnCueStateCallback = @convention(c) (UnsafeMutableRawPointer?, Int32) -> Void
public typealias OnCueSyncCallback = @convention(c) (UnsafeMutableRawPointer?, Int32, UnsafePointer<CChar>?) -> Void
public typealias OnCueAlertingCallback = @convention(c) (UnsafePointer<CChar>?) -> Void

@_cdecl("oncue_alarmkit_state")
public func oncue_alarmkit_state() -> Int32 {
#if canImport(AlarmKit)
    if #available(iOS 26.0, *) {
        return OnCueAlarms.state()
    }
#endif
    return -1
}

@_cdecl("oncue_alarmkit_request")
public func oncue_alarmkit_request(_ context: UnsafeMutableRawPointer?, _ callback: @escaping OnCueStateCallback) {
#if canImport(AlarmKit)
    if #available(iOS 26.0, *) {
        let token = Int(bitPattern: context)
        Task {
            _ = try? await AlarmManager.shared.requestAuthorization()
            callback(UnsafeMutableRawPointer(bitPattern: token), OnCueAlarms.state())
        }
        return
    }
#endif
    callback(context, -1)
}

@_cdecl("oncue_alarmkit_sync")
public func oncue_alarmkit_sync(_ json: UnsafePointer<CChar>, _ context: UnsafeMutableRawPointer?, _ callback: @escaping OnCueSyncCallback) {
#if canImport(AlarmKit)
    if #available(iOS 26.0, *) {
        let data = Data(String(cString: json).utf8)
        let token = Int(bitPattern: context)
        Task {
            let (failures, error) = await OnCueAlarms.sync(data)
            let back = UnsafeMutableRawPointer(bitPattern: token)
            if let error {
                error.withCString { callback(back, failures, $0) }
            } else {
                callback(back, failures, nil)
            }
        }
        return
    }
#endif
    callback(context, -1, nil)
}

@_cdecl("oncue_alarmkit_stop_alerting")
public func oncue_alarmkit_stop_alerting() {
#if canImport(AlarmKit)
    if #available(iOS 26.0, *) {
        OnCueAlarms.stopAlerting()
    }
#endif
}

@_cdecl("oncue_alarmkit_observe")
public func oncue_alarmkit_observe(_ callback: @escaping OnCueAlertingCallback) {
#if canImport(AlarmKit)
    if #available(iOS 26.0, *) {
        OnCueAlarms.observe(callback)
    }
#endif
}

/// "OnCueUpNext", "OnCueAlarm" or "OnCueTasks" (WidgetKind in src/OnCue.Widgets).
@_cdecl("oncue_widgets_reload")
public func oncue_widgets_reload(_ kind: UnsafePointer<CChar>) {
    WidgetCenter.shared.reloadTimelines(ofKind: String(cString: kind))
}

#if canImport(AlarmKit)

/// Stop (and "Open OnCue") on a system alarm: stops the alert and opens OnCue, which shows the ringing screen (with the
/// mission, if the alarm has one: AlarmService.ResumeRing, or the ring window on a cold start). On a
/// locked phone iOS asks for Face ID first. Runs in the app's process (a LiveActivityIntent), started if need be.
@available(iOS 26.0, *)
public struct OpenOnCueIntent: LiveActivityIntent {
    public static let title: LocalizedStringResource = "Open OnCue"
    public static let description = IntentDescription("Stops the alarm and opens OnCue.")
    public static let openAppWhenRun: Bool = true
    public static let isDiscoverable: Bool = false

    @Parameter(title: "Alarm")
    public var alarmID: String

    public init() {
        alarmID = ""
    }

    public init(alarmID: String) {
        self.alarmID = alarmID
    }

    public func perform() async throws -> some IntentResult {
        // For the route log (Settings → About → Last alarm): iOS ran the intent, whether or not OnCue came to the front.
        UserDefaults.standard.set("\(Date().timeIntervalSince1970)|\(alarmID)", forKey: "oncue_open_intent")
        if let id = UUID(uuidString: alarmID) {
            try? AlarmManager.shared.stop(id: id)
        }
        return .result()
    }
}

/// AlarmKit wants a metadata type; OnCue keeps what an alarm means on the .NET side (by id).
@available(iOS 26.0, *)
struct OnCueAlarmData: AlarmMetadata {}

@available(iOS 26.0, *)
struct OnCueSyncRequest: Decodable {
    struct Item: Decodable {
        let id: String
        /// Seconds since 1970 (UTC).
        let at: Double
        let title: String
        /// A sound file in the app bundle, or nil for the system sound.
        let sound: String?
        /// Snooze button length in minutes; 0 = no snooze button.
        let snooze: Int
        /// Stop opens OnCue, and the second button is "Open OnCue" (M26). Optional for older callers.
        let opens: Bool?
    }

    let tint: String
    /// Text on the tint (Midnight: the brand puts dark text on Cue Orange). Optional for older callers.
    let ink: String?
    let stop: String
    let snooze: String
    /// The "Open OnCue" button. Optional for older callers.
    let open: String?
    let alarms: [Item]
}

@available(iOS 26.0, *)
enum OnCueAlarms {
    nonisolated(unsafe) static var observer: Task<Void, Never>?

    static func state() -> Int32 {
        switch AlarmManager.shared.authorizationState {
        case .notDetermined: return 0
        case .denied: return 1
        case .authorized: return 2
        @unknown default: return 1
        }
    }

    static func sync(_ data: Data) async -> (Int32, String?) {
        let request: OnCueSyncRequest
        do {
            request = try JSONDecoder().decode(OnCueSyncRequest.self, from: data)
        } catch {
            return (-1, "bad request: \(error)")
        }

        let manager = AlarmManager.shared
        let existing: [AlarmKit.Alarm]
        do {
            existing = try manager.alarms
        } catch {
            return (-1, "alarms: \(error)")
        }

        var failures: Int32 = 0
        var lastError: String?
        let wanted = Set(request.alarms.compactMap { UUID(uuidString: $0.id) })
        for alarm in existing where !wanted.contains(alarm.id) {
            // A ring in progress or a snooze is never cut off by a re-arm; the app stops those itself.
            if alarm.state == .alerting || alarm.state == .countdown || alarm.state == .paused {
                continue
            }

            do {
                try manager.cancel(id: alarm.id)
            } catch {
                failures += 1
                lastError = "cancel: \(error)"
            }
        }

        let have = Set(existing.map(\.id))
        let now = Date()
        for item in request.alarms {
            guard let id = UUID(uuidString: item.id), !have.contains(id) else { continue }
            let date = Date(timeIntervalSince1970: item.at)
            if date <= now { continue }

            do {
                try await schedule(item, id: id, at: date, request: request, snooze: item.snooze > 0)
            } catch {
                // The snooze button needs a countdown; if that is what failed, ring without it.
                if item.snooze > 0, (try? await schedule(item, id: id, at: date, request: request, snooze: false)) != nil {
                    continue
                }

                failures += 1
                lastError = "schedule: \(error)"
            }
        }

        return (failures, lastError)
    }

    static func schedule(_ item: OnCueSyncRequest.Item, id: UUID, at date: Date, request: OnCueSyncRequest, snooze: Bool) async throws {
        // Stop sits on the system's grey: white. Snooze sits on the tint (Cue Orange): Midnight, as everywhere else.
        let stop = AlarmButton(text: LocalizedStringResource("\(request.stop)"), textColor: .white, systemImageName: "xmark")
        let alert: AlarmPresentation.Alert
        var countdown: AlarmKit.Alarm.CountdownDuration?
        let opens = item.opens == true
        let openIntent: OpenOnCueIntent? = opens ? OpenOnCueIntent(alarmID: id.uuidString) : nil
        if snooze {
            let snoozeButton = AlarmButton(text: LocalizedStringResource("\(request.snooze)"), textColor: color(request.ink ?? "#16142E"), systemImageName: "zzz")
            alert = AlarmPresentation.Alert(title: LocalizedStringResource("\(item.title)"), stopButton: stop,
                                            secondaryButton: snoozeButton, secondaryButtonBehavior: .countdown)
            countdown = AlarmKit.Alarm.CountdownDuration(preAlert: nil, postAlert: TimeInterval(item.snooze * 60))
        } else if opens {
            let openButton = AlarmButton(text: LocalizedStringResource("\(request.open ?? "Open OnCue")"), textColor: color(request.ink ?? "#16142E"),
                                         systemImageName: "arrow.up.forward.app")
            alert = AlarmPresentation.Alert(title: LocalizedStringResource("\(item.title)"), stopButton: stop,
                                            secondaryButton: openButton, secondaryButtonBehavior: .custom)
        } else {
            alert = AlarmPresentation.Alert(title: LocalizedStringResource("\(item.title)"), stopButton: stop,
                                            secondaryButton: nil, secondaryButtonBehavior: nil)
        }

        let attributes = AlarmAttributes<OnCueAlarmData>(presentation: AlarmPresentation(alert: alert),
                                                         metadata: OnCueAlarmData(), tintColor: color(request.tint))
        let sound: AlertConfiguration.AlertSound = item.sound.map { .named($0) } ?? .default
        let configuration = AlarmManager.AlarmConfiguration<OnCueAlarmData>(
            countdownDuration: countdown,
            schedule: .fixed(date),
            attributes: attributes,
            stopIntent: openIntent,
            secondaryIntent: snooze ? nil : openIntent,
            sound: sound)
        _ = try await AlarmManager.shared.schedule(id: id, configuration: configuration)
    }

    static func stopAlerting() {
        let manager = AlarmManager.shared
        guard let alarms = try? manager.alarms else { return }
        for alarm in alarms where alarm.state == .alerting {
            try? manager.stop(id: alarm.id)
        }
    }

    static func observe(_ callback: @escaping OnCueAlertingCallback) {
        observer?.cancel()
        observer = Task {
            var last = Set<UUID>()
            for await alarms in AlarmManager.shared.alarmUpdates {
                let alerting = Set(alarms.filter { $0.state == .alerting }.map(\.id))
                if alerting == last { continue }
                last = alerting
                alerting.map(\.uuidString).joined(separator: ",").withCString { callback($0) }
            }
        }
    }

    /// "#RRGGBB" → Color (Cue Orange comes from brand.css via the app).
    static func color(_ hex: String) -> Color {
        let digits = hex.hasPrefix("#") ? String(hex.dropFirst()) : hex
        guard digits.count == 6, let value = UInt32(digits, radix: 16) else { return .orange }
        return Color(red: Double((value >> 16) & 0xFF) / 255, green: Double((value >> 8) & 0xFF) / 255, blue: Double(value & 0xFF) / 255)
    }
}

#endif
