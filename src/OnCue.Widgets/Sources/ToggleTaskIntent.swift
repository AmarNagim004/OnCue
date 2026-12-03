// The check in the Tasks widget (iOS 17 interactive widgets). It runs in the extension, which can't reach OnCue's
// store: the tick is queued in actions.json and drawn over the snapshot; OnCue applies it when it next opens
// (WidgetService.ApplyActionsAsync). Until then the tick exists only on this phone (DECISIONS §33).
import AppIntents
import WidgetKit

struct ToggleTaskIntent: AppIntent {
    static var title: LocalizedStringResource = "Widget_TasksName"
    static var isDiscoverable: Bool = false

    @Parameter(title: "Widget_TasksName")
    var taskId: String

    @Parameter(title: "Widget_TasksName")
    var done: Bool

    init() {}

    init(taskId: String, done: Bool) {
        self.taskId = taskId
        self.done = done
    }

    func perform() async throws -> some IntentResult {
        SharedStore.appendAction(taskId: taskId, done: done)
        WidgetCenter.shared.reloadTimelines(ofKind: WidgetKind.tasks)
        return .result()
    }
}
