// build.sh compiles this with Sources/Snapshot.swift and Sources/WidgetLogic.swift for the Mac and runs it: the
// fixture written by the C# tests must decode, and the Swift port must draw what WidgetView draws (expected.txt).
//   swiftc Checks/main.swift Sources/Snapshot.swift Sources/WidgetLogic.swift -o check && ./check Fixtures
import Foundation

let dir = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "Fixtures")
guard let data = try? Data(contentsOf: dir.appendingPathComponent("snapshot.json")),
      let s = WidgetSnapshot.decode(data) else {
    print("error: Fixtures/snapshot.json doesn't decode as a version 1 snapshot")
    exit(1)
}

let expected = (try? String(contentsOf: dir.appendingPathComponent("expected.txt"), encoding: .utf8)) ?? ""
var failures = 0
for line in expected.split(separator: "\n") where !line.hasPrefix("#") {
    let want = line.split(separator: "|", omittingEmptySubsequences: false).map(String.init)
    guard want.count == 8, let now = Int64(want[0]) else { continue }
    let next = s.upNext(now)
    let ring = s.nextAlarm(now)
    let skip = s.nextSkip(now)
    let got = [
        want[0], next?.title ?? "", next.map { s.when($0, now) } ?? "", s.nothingMoreToday(now, next: next) ? "1" : "0",
        ring?.time ?? "", ring.map { s.dayLabel($0.date, written: $0.day, now) } ?? "",
        skip.map { s.skipText($0, now) } ?? "", s.nextRefresh(now).map(String.init) ?? "",
    ]
    if got != want {
        print("error: at \(now) the Swift widgets draw \(got.joined(separator: "|")), C# draws \(line)")
        failures += 1
    }
}

print("Checked \(s.events.count) events, \(s.alarms.count) alarms, \(s.tasks.today.count + s.tasks.anytime.count) tasks; \(failures) differences")
exit(failures == 0 ? 0 : 1)
