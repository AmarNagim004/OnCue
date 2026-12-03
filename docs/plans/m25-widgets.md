# M25: Home-screen widgets, and alarms that are hard to silence (plan)

Planned 2026-12-03. Branch `milestones-1-3`, up to date with `main` at 82db24f.

Two things, from the user's requests on the same day:
- **Widgets.** OnCue's most glanceable facts are the next event with its room, the next alarm and today's tasks. Widgets put them on the home screen (and on the iPhone lock screen) without opening the app. The web gets no widgets.
- **Alarms that are hard to silence** (part 5). Alarmy shows its full-screen alarm even after it was closed from recents; OnCue shows a notification. The volume has to stay at maximum. An alarm whose mission isn't done has to come back at once when OnCue is closed.

There are six parts.
- Parts 0–4 are the widgets:
  - Part 0 is a go/no-go spike for iOS: the whole iOS side depends on something that can't be checked from Windows.
  - Part 1 (Core) is independent of it.
  - Part 2 (Android) needs part 1.
  - Part 3 (iOS) needs parts 0 and 1.
  - Part 4 is a bonus that reuses part 3's extension.
  - **Android can ship before iOS** if the spike fails or takes longer.
- **Part 5 (alarms) doesn't depend on the widgets and should go first**: a missed alarm matters more than a widget. Only 5f uses the Xcode build from part 3.

---

## The widgets

Three widgets. Size decides how much each one shows, so the widget gallery stays short.

| Widget | iPhone | Android | Shows | Tap |
|---|---|---|---|---|
| **Up next** | small, medium, large; lock screen rectangular + inline | 2×2, resizable to 4×4 | the current or next event | the event's sheet |
| **Next alarm** | small; lock screen circular, rectangular, inline | 2×1, resizable to 2×2 | the next ring | Alarms (wake-up: Automatic alarms) |
| **Tasks** | medium, large | 4×2, resizable to 4×4 | today's open tasks, then Anytime | the task's sheet; the check ticks it off |

- **Up next.**
  - Small: the current or next event. It shows the title, "in 25 min" or "Now · until 10:30", the room and floor ("WD.04.002 · Floor 4", "Online", the same text the reminders use) and the calendar's colour bar.
  - Medium: the same, plus the next two events today.
  - Large: today's agenda (up to 8 events) and "3 tasks today".
  - After the last event of the day: "Nothing more today", then tomorrow's first event.
  - Lock screen: rectangular shows the next event and its room; inline shows "09:00 Web App · WD.04.002".
- **Next alarm.**
  - The big time, the day (Today / Tomorrow / Tuesday, the same rule as `UiFormat.AlarmDay`), and the alarm's label. A wake-up alarm shows "Your day starts with {event} at 09:00" instead of the label.
  - The rest of a wake-up series as chips.
  - "Tuesday skipped" when a skipped day comes before the next ring.
  - Lock screen: the alarm icon and the time.
- **Tasks.**
  - `PlannerStore.OpenForToday`, then `Anytime()`, each with a check you can tap, then "+3 more".
  - A + opens quick capture in the app.
  - A ticked task shows the tick, then folds away on the next update, as `OcTaskRow` does in the app.
- **Empty states.** "Add a calendar" when there are no calendars, "Open OnCue once" before the first snapshot, and "No alarms set" / "No tasks today".
- **Stale data.** When the snapshot is more than 24 h old, a subtle "Open OnCue to update" line appears.

**Not in this milestone:**
- choosing calendars or a project per widget (widget configuration);
- iOS Control Center controls and Android quick-settings tiles ("quick alarm 10 min");
- skipping an alarm from the widget (one accidental tap would be too costly);
- the web.

## Architecture: one snapshot, two renderers

```
CalendarStore, AlarmService, WakeUpService, PlannerStore   (Changed events)
        │
WidgetService (Core): debounce 2 s, build, skip when unchanged
        │  WidgetSnapshotBuilder (pure, tested)
IWidgetHost: write widgets.json + reload the changed widgets
        ├── Android: AppWidgetProviders in C# (RemoteViews), same process
        └── iOS: widget extension in SwiftUI, reads widgets.json from the App Group
```

**Why a snapshot.**
- On iOS a widget is a separate Swift process with a tight memory limit: it can't run .NET or our Core.
- On Android the provider runs in our process, but a cold start through Ical.Net inside a broadcast receiver is too slow (the first pass is slow on phones, see CLAUDE.md).
- So the app works out everything in advance: what's next, what's skipped, which texts. Both platforms render the same small JSON document, and the logic is written once, in Core, with tests.

### Snapshot (`OnCue.Core/Widgets`)
- **`WidgetSnapshot`** (record, registered in `CoreJson`):
  - `Version` and `WrittenAt`;
  - `Culture` (OnCue's language, so widgets follow the in-app language choice, not only the device's), `TimeZone`, `Clock24h`;
  - `Texts`: the localised labels the widgets need. A Core `WidgetStrings` record, filled from `Strings.resx` by `LocalizedTexts.ApplyTo` like `AlarmStrings` and `ReminderStrings`, so Core never needs the UI's `IStringLocalizer`;
  - `Events`: the next 48 h, at most 40. Each has an id, title, start, end, all-day flag, colour key (`EventColors`), `Where`, online flag and alarm mark. `Where` is already formatted, by Core's `ReminderText.Where`;
  - day labels (Today / Tomorrow / weekday) worked out in Core with the same rule as `UiFormat.AlarmDay`, which moves to Core so the UI and the widgets share it;
  - `Alarms`: the next 5 rings. Each has the alarm id, the time and the title. A wake-up ring also has its day and that day's first event. The list also holds the skipped days;
  - `Tasks`: today's open tasks (at most 12) and Anytime (at most 6), with totals. Each has an id, title, project colour, time and done flag;
  - `State`: `Ready`, `NoCalendars` or `Loading`;
  - `Boundaries`: the moments when what's shown changes (event starts and ends, midnight, alarm rings). iOS timeline entries and Android's update alarms both come from this list.
- **`WidgetSnapshotBuilder.Build(...)`** is pure. Its inputs are the ones Today uses:
  - `CalendarStore.EventsBetween` with Today's filters (hidden, cancelled, HR placeholders without a room);
  - `LocationFor` (online and room overrides, M24);
  - `AlarmService.Next` and the following rings;
  - `WakeUpService.AlarmsFor` and `SkipDates`;
  - `PlannerStore.OpenForToday` and `Anytime`.
- **`WidgetService`** (Core):
  - It subscribes to `Changed` on the four stores, to the language switch and to the day changing (a timer at local midnight).
  - It waits 2 s (debounce) and then builds. It writes only when the JSON differs (hash), and reloads only the widgets whose part changed.
  - `SyncCoordinator` starts it, like `PlanRolloverService`. The background refreshes call `RefreshNowAsync()`: Android `SyncJobService` and `AlarmSystemReceiver` (boot and time changes), and iOS `BGAppRefreshTask`.
- **`IWidgetHost`** (`OnCue.Core.Abstractions`):
  - `Supported`;
  - `WriteAsync(json)`;
  - `Reload(WidgetKinds)`;
  - `TakeActionsAsync()`: the ticks the iOS widget queued (part 3).
  - The web registers a no-op.
- **Device-local.** The snapshot is a file outside `IKeyValueStore`: nothing is added to `SyncCollections`.
- **Privacy.** The snapshot holds titles, rooms and task titles only. It never holds subscription URLs, tokens, notes or descriptions.

### Deep links
- **Routes.** `oncue://open/today`, `/event/{id}`, `/task/{id}`, `/alarms`, `/alarms/automatic` and `/plan/add` (quick capture).
- **Core:** `AppLink.TryParse` accepts only these routes. Ids are checked, and anything unknown opens Today. Ids are URL-encoded, because event ids contain the calendar id and the UID.
- **UI:** an `AppLinks` queue, like `IncomingImports`. `AppShell` opens the target the way `OnReminderOpen` already does: an event → `Sheet.Open`, a task → `PlanSheets.OpenTask`.
- **iOS:** register the `oncue` scheme in `CFBundleURLTypes`. `IosIntegration.OpenUrl` takes host `open` and leaves `auth` to WebAuthenticator. Check that Google sign-in still works.
- **Android:** a widget's `PendingIntent` targets `MainActivity` explicitly, with the link as its data. No new exported intent filter is needed. `MainActivity` passes the link on in `OnCreate` / `OnNewIntent`.

## Part 0: iOS spike (go/no-go)

**The question.** Does a **sideloaded** build's widget extension share an App Group with the app? A widget can only read the app's data through an App Group container.

**Why it might not.**
- Today's `.ipa` is unsigned, so the binary carries no entitlements.
- Sideloadly and AltStore register capabilities from the entitlements they find in the binary. So CI has to ad-hoc sign the app and the extension with their entitlements (`codesign -s - --entitlements`, extension first) before zipping.
- The tools can also rename the group. Reportedly AltStore appends the team id and lists the real names in the Info.plist key `ALTAppGroups` (to confirm). So the app and the extension both look the group up at run time:
  1. `ALTAppGroups`;
  2. then `group.<the actual bundle id>`;
  3. then `group.com.oncue.app`.
- The extension reads the host app's Info.plist, two folders up from its own bundle.

**The spike.**
- The smallest widget extension: one small widget that shows a line read from the group container. It is built in CI, embedded in the app and signed as above.
- The app writes "hello + time" there at start-up and logs the group it resolved.
- Install it with Sideloadly (what `docs/ios-sideload.md` uses first), and AltStore if you use that. On the iPhone, check:
  - does the widget appear in the gallery?
  - does it show the app's line?
  - how many App IDs did the install use (the free account allows 10 a week)?
  - does a re-install or a 7-day refresh keep the widget working?

**If it fails.** Android goes ahead on its own. iOS widgets wait for a paid Apple Developer account, where App Groups certainly work. This gets recorded in DECISIONS. There is no workaround without an entitlement: a shared keychain would need one too.

## Part 1: Core (snapshot, service, links)

- `OnCue.Core/Widgets`: `WidgetSnapshot`, `WidgetSnapshotBuilder`, `WidgetService`, `WidgetKinds`, `WidgetAction`, `AppLink`.
- New strings: `Widget_*` in both resx files, for the in-widget labels, the gallery names and the gallery descriptions.
- `IWidgetHost` with the web no-op. The MAUI hosts are in parts 2 and 3.
- **Applying queued actions** (`TaskDone(id, done, at)`):
  - an action for a task that no longer exists is ignored;
  - an action already applied (the same task, at or before its `CompletedAt`) is ignored, so a repeating task can't advance twice;
  - after the actions are applied, the snapshot is rebuilt.

## Part 2: Android widgets (C#, no Kotlin)

- **Code** (`Platforms/Android/Widgets/`):
  - `UpNextWidget`, `AlarmWidget` and `TasksWidget` (one `AppWidgetProvider` each). Each has `[BroadcastReceiver(Exported = true)]`, the `APPWIDGET_UPDATE` filter and `[MetaData("android.appwidget.provider")]`;
  - `WidgetRenderer` turns the snapshot into `RemoteViews`;
  - `WidgetSchedule` handles the next update;
  - `AndroidWidgetHost` writes `files/widgets.json` and calls `AppWidgetManager.UpdateAppWidget`.
- **Resources:**
  - `layout/widget_*.xml`;
  - `xml/widget_*_info.xml`, with `targetCellWidth/Height`, `resizeMode`, `previewLayout` (12+) and a description;
  - `drawable/` vector icons;
  - widget colours in `values/` and `values-night/`;
  - gallery strings in `values/` and `values-nl/`.
- **One source for colours, strings and icons.**
  - `tools/gen-widget-resources.py` writes the colours (brand.css and tokens.css, including the eight `--event-*` keys) and the strings (the `Widget_*` keys of `Strings.resx` / `Strings.nl.resx`), for Android and for iOS.
  - The icons come from the icon pack: `build.py` gets a VectorDrawable output for the few icons the widgets use (alarm, alarm-off, pin, floor, online, check, plus, calendar).
  - The output is committed, like the alarm sounds. A test fails when it's out of date with the resx or brand.css.
- **Sizes.**
  - Android 12+: responsive `RemoteViews(IDictionary<SizeF, RemoteViews>)`.
  - Android 8–11: `OnAppWidgetOptionsChanged` picks the layout.
  - **Fixed rows, no collection adapters:** up to 8 events and 6 tasks, then "+N more". There is one code path for API 26–36, and every row gets its own `PendingIntent`.
- **Time.**
  - Absolute times always ("09:00–10:30"). The relative text ("in 25 min") is worked out when the widget is drawn.
  - Updates come from a non-waking `AlarmManager.SetWindow(RTC)` at the next boundary, and every 5 minutes in the hour before the next event.
  - `updatePeriodMillis="0"`: Android's minimum of 30 min isn't useful here. Our own schedule and the app's updates cover it.
- **Ticking a task off.**
  1. A broadcast `PendingIntent` with the task id goes to `TasksWidget`.
  2. `GoAsync()` runs `PlannerStore.SetDoneAsync` through `IPlatformApplication.Current.Services`, as `AlarmSystemReceiver` does.
  3. The sync outbox picks the change up as usual, and repeating tasks make their next task as usual.
  4. The row redraws at once with the tick.
- **Look.**
  - The brand surfaces (Paper / Midnight), with Cue Orange accents and Midnight text on orange.
  - The system corner radius on 12+.
  - Outfit for times through `res/font`. Check that launchers render it; otherwise use the system font.
  - Not the Android 12 dynamic colours: brand first.

## Part 3: iOS widget extension (SwiftUI)

- **Files** (`src/OnCue.Widgets/`):
  - `project.yml` (XcodeGen);
  - `Sources/`: the widget bundle, `Snapshot.swift` (a Codable mirror of the snapshot), the timeline provider, the views per widget and size, `ToggleTaskIntent`, and the group lookup;
  - `Resources/`: generated colour assets, SVG icons from the icon pack (template rendering), `en.lproj` / `nl.lproj` strings, Outfit and Inter (copies from wwwroot);
  - `OnCueWidgets.entitlements`;
  - `build.sh`.
- **Why Xcode here, when DECISIONS §17 chose plain `swiftc`.**
  - An extension needs asset catalogs and localised resources.
  - Interactive buttons need **App Intents metadata**, which only Xcode's build generates. §17 ran into exactly that.
  - XcodeGen keeps the project as a reviewed text file; no `.xcodeproj` is committed. Its version is pinned in CI.
- **`build.sh`:**
  1. `xcodegen generate`;
  2. `xcodebuild` of the extension target for `iphoneos` and `iphonesimulator` (Release, `CODE_SIGNING_ALLOWED=NO`);
  3. the output is `build/Release-iphoneos/OnCueWidgets.appex`.
  - Bundle id `com.oncue.app.widgets` (it must start with the app's id). The minimum is iOS 17, the app's, which also covers interactive widgets.
- **`OnCue.App.csproj`.**
  - `AdditionalAppExtensions` when the appex exists, the same pattern as the AlarmKit framework. The .NET iOS 27.2 SDK supports it (checked in `Xamarin.Shared.targets`). Its metadata: `Name` `OnCueWidgets`, `BuildOutput` `Release-iphoneos` / `Release-iphonesimulator` by `ComputedPlatform`, and `CodesignEntitlements`.
  - The app gets its own `Platforms/iOS/Entitlements.plist` with the group.
- **Reload from C#.**
  - WidgetKit isn't bound in .NET (checked: `Microsoft.iOS.dll` 27.2 has no WidgetKit types).
  - So the existing Swift bridge gets one more `@_cdecl`, `oncue_widgets_reload(kind)`, which calls `WidgetCenter.shared.reloadTimelines(ofKind:)`.
  - This replaces the third-party `WidgetCenterProxy` package that Microsoft's guide uses.
- **Timeline.**
  - One entry per boundary (at most about 30), with the policy `.after(last boundary or +6 h)`.
  - Countdowns use `Text(date, style: .relative)` / `Text(timerInterval:)`, so there are no per-minute entries.
  - The locale comes from the snapshot's `Culture`.
- **Ticking a task off** (`Button(intent: ToggleTaskIntent)`).
  - The intent runs in the extension, which can't touch our SQLite store.
  - It appends `{taskId, done, at}` to `actions.json` in the group, marks the task done in its own copy of the snapshot, and reloads.
  - The app takes the queue at start-up and on every return to the foreground (`TakeActionsAsync` → `SetDoneAsync`), then rewrites the snapshot.
  - **Until OnCue opens again, the tick exists only on that phone.** Other devices see it after the next sync. Record this in DECISIONS.
- **Lock screen.**
  - Titles are `.privacySensitive()`: check that they're hidden while the phone is locked.
  - Icons are `widgetAccentable`, and every widget has `containerBackground(for: .widget)` (iOS 17 requires it).
- **File protection.** The snapshot is written with `CompleteUntilFirstUserAuthentication`, so lock-screen widgets can read it.
- **CI.**
  - Both iOS workflows run `src/OnCue.Widgets/build.sh` after the AlarmKit bridge.
  - The sideload workflow ad-hoc signs as in part 0. It checks that `PlugIns/OnCueWidgets.appex` exists and that its `NSExtensionPointIdentifier` is `com.apple.widgetkit-extension`.
  - The simulator smoke test checks that the app still launches with the extension embedded. Widgets themselves are checked on the phone.

## Part 4 (bonus): AlarmKit's snooze countdown

- DECISIONS §17 left open how a snooze countdown shows, because AlarmKit wants a Live Activity widget extension for countdowns and none was shipped.
- With the extension from part 3, add `ActivityConfiguration(for: AlarmAttributes<OnCueAlarmData>.self)`: a countdown on the lock screen and in the Dynamic Island, in brand colours.
- The metadata type must match the bridge's `OnCueAlarmData`. Either the extension links `OnCueAlarmKit.framework` from the app's `Frameworks` folder, or it declares an identical struct. Check which one ActivityKit accepts.
- Drop this part if it fights back: alarms work without it.

## Part 5: Alarms that are hard to silence (both phones)

**The user's feedback** (2026-12-03). It came with a screenshot of an Alarmy alarm on a locked iPhone: AlarmKit's full-screen alert, with "slide to stop" and the app's name.
1. Alarmy shows that screen even after it was closed from recents. OnCue shows a notification.
2. In OnCue you can turn the volume down and it stays down. It must stay at maximum: when it's turned down, it goes back up.
3. When OnCue is closed from recents while an alarm rings and the mission isn't done, the alarm must ring again as soon as possible.

**Goal:** make it very hard to silence an alarm before its mission is done.

### What happens now (from the code)

**iPhone:**
- **The notification is by design (M11, DECISIONS §21).** While OnCue runs in the background, `TakeOverAsync` (`IosAlarms.Background.cs`) cancels the ring's AlarmKit alarm 5 s ahead and rings with OnCue's own player.
  - iOS never lets an app draw its own screen on the lock screen, so what shows is the "Tap to stop" notification.
  - Alarmy's screen is AlarmKit's own alert, which Alarmy leaves in place.
- **A notification even after OnCue was closed** means the phone is in notification-chain mode: AlarmKit isn't allowed or wasn't asked yet, or the framework is missing from the build. The Alarms page should then show "Let your alarms ring like real alarms". 5a makes the mode visible.
- **Volume:**
  - The hold uses an off-screen `MPVolumeView` slider (`HoldMaxVolume`: a KVO observer plus a check every second).
  - §21 left "does it work while the phone is locked" unverified, and the user's report says it doesn't, at least in the background.
  - AlarmKit's own sound plays at the ringer volume, which no app can set. Apple's AlarmKit FAQ says a hardware button stops an alerting alarm (§20).
- **Closed mid-ring:** the backup system alarm is kept `InAppBackupLead` = 90 s ahead and re-armed every 60 s. That allows up to about 2.5 minutes of silence.
- **OnCue not running:** a mission alarm has 10 follow-ups, 2 minutes apart (`AlarmPlanner.FollowUps` / `FollowUpEvery`). Each stop on the lock screen buys 2 minutes, and after about 20 minutes they run out.

**Android:**
- **What already works** (§20, §21):
  - the volume is held by a 500 ms tick on the alarm stream;
  - the volume keys are swallowed on the ringing screen;
  - the screen comes back on top with "Display over other apps".
- **Without that permission,** an unlocked phone shows the full-screen intent as a heads-up notification. That's Android's rule.
- **Bug:** `AlarmRingService` returns `Sticky`, but a sticky restart after a kill comes with a null intent, and `OnStartCommand` then calls `StopRinging()`. A phone that kills the process when it's swiped from recents (Xiaomi, some Samsung settings) silences the alarm for good.
- There is no `OnTaskRemoved`, and nothing rings again when the process dies.
- The 30-minute safety stop (`MaxRing`) ends the ring for good, mission or not.

### The design: layers that bring each other back

Each layer covers what the one before it can't, and silencing one layer starts the next within seconds. The timing rules live in Core (`RingGuard`, below), so both phones share them.

**5.0. Bug, fix first: the alarm keeps coming back, but OnCue shows no mission.**

The user's report (2026-12-03): an alarm was ringing, OnCue was closed, the alarm came back a while later, and opening OnCue showed no mission. It keeps happening.

**Cause** (iPhone, from the code):
1. While an alarm rings, `AlarmService.OnRingAsync` saves it as ringing (`AlarmRuntime.Ringing`). After the process dies, that is still saved.
2. On the next start, nothing opens the ringing screen:
   - `SettlePastRingsAsync` only looks for a ringing alarm when `Ringing` is empty, so it finds nothing, and `RearmAsync` doesn't raise the ring.
   - `IosAlarmScheduler.OnForeground` asks for the ringing screen only when its own player (`_ringing`) rings, and in a new process it doesn't.
   - So OnCue opens on Today, with no mission.
3. `RearmAsync` still adds the saved ring as `ActiveRing`, with follow-ups starting 2 minutes from now. Every open, resume and background refresh pushes them on again, so **the follow-ups never end**.
4. Keeping OnCue open doesn't help either. When a follow-up starts alerting while OnCue is in front, the AlarmKit observer (`IosAlarms.cs`) sees that `Current` is this alarm, assumes the mission is on screen, and silences the alert.
5. The only way out today is deleting the alarm: `DeleteAsync` clears `Ringing`.

**Fix:**
- **Core:** `AlarmService` raises the ring whenever a saved ring isn't on screen:
  - on the first re-arm after start-up;
  - from a new `ResumeRing()`, which the platforms call on every return to the foreground (iOS `OnForeground` asks `AlarmService.Current`, not its own player).
  - The ringing screen then starts the sound (`EnsureSoundAsync`) and shows the mission.
- **The ringing screen says when it's showing** (`AlarmService.ScreenShowing`, set by `RingingPage`). The iOS observer silences a follow-up only when it is; otherwise it opens the screen.
- **A way back that can't be missed:** while a ring is going and its screen isn't open, an `AppShell` banner says "Your alarm is still on · Finish the mission" and opens it.
- **Android** has the same path (a saved ring, the service gone after a kill). `MainActivity` already calls `RequestShowRing` on resume, so there it opens. 5h makes the sound come back too.

**5a. iPhone: the system alarm always shows (the screen from the screenshot).**
- The takeover no longer cancels the AlarmKit alarm. AlarmKit presents every ring:
  - full screen on the lock screen;
  - a banner when the phone is in use;
  - in the Dynamic Island.
  - That is also what you get when OnCue was closed.
- **When OnCue is in front, it stays as now:** the in-app ringing screen, its own sound and the volume hold (which works in front), with the system alert silenced (`StopAlerting`).
- **The Alarms page shows how alarms ring:** "as system alarms" or "as notifications" (and why), so a phone stuck in chain mode is visible. The AlarmKit state and whether the framework is loaded go behind the i.

**5b. iPhone: OnCue's own sound alongside, at full volume.** When OnCue is alive at the ring (the keep-alive), it also starts its own player with the volume held. Which variant depends on the device spike (5g):
- **If an AlarmKit alert doesn't interrupt OnCue's audio:** OnCue's player rings at 100 % media volume next to AlarmKit. To avoid two sounds, the claimed ring's AlarmKit alarm is re-scheduled with a silent sound; the screen stays, and the backup follow-up keeps the real sound.
- **If it does interrupt:** AlarmKit plays the real sound, and OnCue's player starts the moment the alert stops (5c).
- Either way, the volume hold runs whenever OnCue's player rings.
- If 5g shows that iOS refuses volume changes from the background, that goes in DECISIONS: no app can hold the volume there, and the layers below keep the alarm going.

**5c. iPhone: stopped without the mission → back in seconds.**
- The bridge's `oncue_alarmkit_observe` already reports when the set of alerting alarms changes.
- When one of ours stops (slide to stop, a volume or side button) and its mission isn't done, OnCue (if it's alive) does three things at once:
  - it keeps or starts its own sound, with the volume held;
  - it schedules a new AlarmKit alarm for the same ring 3 s later, so the full-screen alert comes back;
  - it posts the "Tap to stop" nudge.
- So a volume press or a slide silences the alarm for a few seconds at most.

**5d. iPhone: when OnCue isn't running.**

**Why follow-ups matter here.** They only matter when OnCue isn't running: while it runs, 5c brings the alarm back in 3 s, and 5f would do the same with OnCue closed. Without OnCue, nothing can react to "Stop", so the follow-ups are scheduled in advance at fixed times. After a stop, the silence lasts until the next one: at most the spacing, on average half of it.

**Why not every few seconds.** The spacing is limited by three things:
1. **The budget.**
   - All upcoming alarms share the system alarms armed at once (`MaxSystemAlarms` = 48, our own margin; AlarmKit documents no limit).
   - Today `FollowUpSeries` gives every mission ring its whole chain and stops at the first ring that doesn't fit. Long chains would then push the next days' alarms out until OnCue runs again. That would be worse than a slow follow-up.
   - So the planner changes: **every ring's first alarm is armed before any ring's follow-ups.** The follow-ups then go to the nearest ring first.
2. **Overlap.** An alarm nobody touches keeps ringing by itself. Pre-scheduled follow-ups also fire while it is still alerting, and what iOS does with several at once is unknown (stack, replace or queue): 5g checks it.
3. **The real limit.** How many alarms AlarmKit actually accepts: 5g measures it.

**The new spacing** (instead of every 2 minutes for 20 minutes): mission alarms get follow-ups **every 20 s for the first 5 minutes**, then **every minute up to 30 minutes**. That's 40 alarms for the nearest ring.
- They stop where the next ring begins.
- Once 5g has measured the real limit, `MaxSystemAlarms` goes up to match (with a margin).
- If overlapping alerts behave badly, the first 5 minutes go to 30 s.

**5e. iPhone: swiped away mid-ring.**
- **On `WillTerminate`,** with a ring whose mission isn't done, OnCue schedules an AlarmKit alarm for 3 s later. It waits up to 2 s for the bridge, as `OnTerminate` already does for its "OnCue was closed" notification, which stays.
- **Not every kill sends `WillTerminate`** (memory pressure, a crash), so the backup gets tighter too:
  - `InAppBackupLead` goes from 90 s to 20 s;
  - while OnCue rings, the backup is re-armed every 10 s instead of every 60 s;
  - the worst-case gap goes from about 2.5 minutes to 20 s.

**5f. iPhone (needs part 3's Xcode build): ring again at once, even with OnCue closed.**
- AlarmKit's `stopIntent` is a `LiveActivityIntent`. iOS runs one **in the app's process, and starts the app in the background if needed**. Its `perform()` would run when the user slides to stop, and would:
  - schedule the next alarm 3 s later;
  - start the keep-alive, so 5b and 5c take over again.
- A `secondaryIntent` "Start mission" can open OnCue straight on the ringing screen.
- §17 rejected intents because App Intents metadata needs a target built by Xcode. Part 3 adds one, so the spike is: does iOS find an intent in an Xcode-built framework (`AppIntentsPackage`) inside a .NET app? If it doesn't, 5c–5e stand without it.

**5g. iPhone: a device spike first.** A diagnostics build answers six questions, and the results go in DECISIONS:
1. Does an AlarmKit alert interrupt OnCue's playback?
2. Does the `MPVolumeView` slider change the volume while the phone is locked and OnCue is in the background? (Log `OutputVolume` before and after.)
3. What does a follow-up do while the previous alert still shows? Check it at 20 s spacing.
4. Does an alarm scheduled from `WillTerminate` ring?
5. (With part 3.) Does the `stopIntent` run after a swipe from recents?
6. How many AlarmKit alarms can be armed at once? Schedule 150 far in the future, count the failures, then cancel them.

**5h. Android: the ring survives being swiped away or killed.**
- **Sticky restart:**
  - When the ring starts, save it (alarm id, title, sound, start time) in `SharedPreferences`.
  - A restart with a null intent resumes that ring instead of stopping, and the alarm stream goes back to maximum.
  - The record is cleared when the mission is done, on snooze, or when Core stops the ring.
- **`OnTaskRemoved`:** while a ring isn't done, bring the ringing screen back at once (with "Display over other apps") and post the full-screen notification again.
- **A dead-man's switch:**
  - While ringing, an exact alarm (`SetAlarmClock`, already allowed for an alarm app) is kept 10 s ahead, and the tick pushes it on every 5 s.
  - If the process dies, it fires within 10 s, and `AlarmReceiver` starts the ring again.
  - It is cancelled with the ring.
- **No silent end:** after 30 minutes (`MaxRing`), the sound stops for 5 minutes and then rings again while the mission isn't done. It stays a safety valve for a stuck player, not a way out.
- **"Display over other apps" is asked earlier:**
  - It comes at the first alarm save, right after notifications (`AlarmAccess.AskOnceAsync`), with our own explainer: without it, an unlocked phone only shows a notification.
  - The warning on the Alarms page stays.
- **Phones that kill apps for battery:** the Alarms page links to the phone maker's setting where there is one (Samsung "Never sleeping apps", Xiaomi "Autostart").

### What can't be done (said in the app and in DECISIONS)
- **iPhone:**
  - No app can draw over the lock screen or other apps except through AlarmKit's own alert.
  - A force-quit app can't run, so only the system alarms (5d) and an intent (5f) ring then.
  - The ringer volume of AlarmKit's sound can't be held.
- **Android:** Force stop in Settings cancels everything, alarms included. Nothing comes back until OnCue is opened.

---

## Tests (xUnit, `tests/OnCue.Core.Tests`)
- `WidgetSnapshotBuilder`, with `FakeTimeProvider`:
  - the current event vs the next one;
  - all-day events;
  - hidden, cancelled and placeholder events;
  - online and room overrides in `Where`;
  - the last event of the day, then tomorrow;
  - a wake-up alarm vs your own alarm;
  - a skipped day;
  - disabled and quick alarms;
  - task order and limits, Anytime;
  - boundaries across midnight and DST weekends;
  - an empty store and no calendars.
- `WidgetService`: the debounce, no write when nothing changed, only changed widgets reloaded, a rebuild after the language switch and after midnight.
- Queued actions: a deleted task, the same action twice, a repeating task.
- `AppLink.TryParse`: every route, encoded event ids, garbage, unknown routes.
- **JSON contract:** a test writes a fixed snapshot to `src/OnCue.Widgets/Fixtures/snapshot.json`. The Swift previews decode the same file, so a renamed field breaks loudly.
- The generated Android/iOS strings and colours match the resx and brand.css; every `Widget_*` key has a Dutch value (the existing resx test).
- **The stuck ring (5.0), the regression test first:**
  - a ring saved by a process that died opens the ringing screen on the next start (a new `AlarmService` over the same storage);
  - `ResumeRing()` raises it on return to the foreground;
  - the follow-ups end once the mission is done.
- `AlarmPlanner` (part 5):
  - the new spacing (20 s, then 1 min) and the 30-minute window;
  - every ring's first alarm armed before any follow-up, also with several mission rings over several days;
  - chains stopping at the next ring;
  - `RingWindow` with the new values.
- `RingGuard` (part 5, new, pure, in Core): given a ring's state and an event (alert stopped, app terminating, tick, process restart), it decides what comes next:
  - show the alert again 3 s later;
  - keep the backup 20 s ahead (iPhone) or 10 s ahead (Android);
  - resume the ring;
  - or nothing: the mission is done, the alarm is snoozed, or it's a test ring.
  - Both phones call it, so the timing rules are tested once.
- Android's resume record: written and read back, and a stale record (older than the ring window) is ignored.

## Finishing the milestone (working rules)
- Build Android, iOS (compile check here, `.ipa` from CI) and web; `dotnet test` passes for both test projects.
- Android emulator (API 36, plus one older API such as 30): add each widget, resize it, tick off a task, tap through to the event and task sheets, switch dark mode and Dutch, and reboot. Take screenshots.
- CHANGELOG "Milestone 25", DECISIONS §33, SPEC §11 item 25, CLAUDE.md "Where things stand", and `docs/test-checklists/m25-widgets.md`.
- The iPhone checklist covers:
  - the gallery shows all three widgets in English and Dutch;
  - the widgets update after a change in the app and after a sync from another device;
  - a countdown ticks without opening the app;
  - a tick from the widget reaches the app and syncs once OnCue opens;
  - the lock-screen widgets hide titles while locked;
  - the widgets survive a re-install and the 7-day refresh;
  - (part 4) a snooze countdown.
- **Alarm checks (part 5), Android emulator first, then both phones:**
  - Android:
    - kill the process mid-ring (`adb shell am kill`, and `kill -9` on the emulator): the alarm rings again within 10 s;
    - swipe OnCue away mid-ring: the ringing screen comes back;
    - on an unlocked phone with the permission granted, the ringing screen opens at once (not a notification);
    - turn the volume down from another app: it goes back up;
    - after 30 minutes the alarm rings again 5 minutes later.
  - iPhone, the stuck ring (5.0): let a mission alarm ring, swipe OnCue away, wait for the follow-up, then open OnCue. The mission is on screen, and once it's done the follow-ups stop.
  - iPhone, the same alarm in three situations: OnCue in front, OnCue in the background, OnCue swiped away beforehand.
    - The full-screen alert shows on the lock screen in all three.
    - Slide to stop without the mission: it's back within seconds while OnCue runs, and within a minute when it doesn't.
    - Volume down while it rings: it goes back up (or the 5g result is written down).
    - Swipe OnCue away mid-ring: it rings again within 20 s.

## Risks
- **App Groups on sideloaded builds:** that is part 0's job. If they don't work, iOS widgets need a paid account.
- **Free Apple ID.** It allows 10 App IDs at a time, and each expires after a week. An app with an extension uses more than one (AltStore's FAQ: the count depends on the extensions). Re-installs under a changed bundle id use more.
- **iOS reload budget.** Background reloads are limited per day; reloads while OnCue is in front don't count. `WidgetService` skips unchanged snapshots and reloads only the widgets that changed.
- **Stale data while OnCue doesn't run.** The snapshot covers 48 h, so time passing is fine. A changed feed or another device's edit only shows after the app or a background refresh runs. Background refresh is best effort on iOS.
- **Launchers differ** (Pixel, Samsung One UI) in cell sizes, corner radius and custom fonts in `RemoteViews`.
- **XcodeGen and Xcode on the runner:** pin both, as `XCODE_VERSION` already is.
- **iPhone alarm behaviour depends on the device spike (5g).** Two answers decide how loud and how stubborn an iPhone alarm can be: whether AlarmKit interrupts OnCue's audio, and whether the volume can be set from the background. Apple documents neither.
- **Stubborn on purpose.** Follow-ups every 20 s, and an alert that comes back after slide to stop, also catch an alarm the user meant to stop on the lock screen. That is only fair once 5.0 is fixed: a ring that comes back must always lead to its mission. The mission is the only way out, as the user asked. Alarms without a mission keep working as now: the system Stop ends them.
- **Battery:** the iPhone backup re-arm every 10 s and Android's 5 s push only run while an alarm rings.
