# OnCue: working notes for Claude

Mobile-first calendar + alarm app (iOS, Android, web) on .NET 10 Blazor: a shared Razor Class Library UI,
a .NET MAUI Blazor Hybrid head and a Blazor Web App (WebAssembly).

## Read first
1. `docs/SPEC.md`: the product brief (features, milestones, test expectations).
2. `DECISIONS.md`: how and why things were decided. Wins over the spec where they differ; add to it when you decide something.
3. `CHANGELOG.md`: what each milestone delivered, what was verified, and what wasn't.
4. `docs/test-checklists/`: per-milestone device checklists.

## Where things stand
- Milestones 1–12, 15 and 19–25 are done: Foundation, Import & sync (+ brand kit), Events & notes, Reminders, Alarms, Wake-up rules, AlarmKit, Work schedule calendar, Polish, Phone feedback, Ringing like Alarmy, Dutch, Accounts and sync, Plan, Backlogs, Desktop and sprint feedback, Icons and motion, Task reminders, Phone feedback round 2, Widgets and hard-to-silence alarms. Still open in the spec (§11): M13 more missions (QR/barcode, typing, memory), M14 edit one occurrence, M16 web push, M17 calendar sharing, M18 write back to Google/Outlook. The backend exists now (M15: `OnCue.Web` on the user's VPS, Docker + Caddy); M16–M18 build on it.
- M10 (DECISIONS §20): swipe rows (`OcSwipeRow` + `initSwipe`; events via `EventActions.SwipeAwayAsync`), the + menu (`Layout/FabMenu.razor`, phones only) with quick alarms (`QuickAlarmSheet` → `AlarmService.AddQuickAsync`; `Alarm.Quick` alarms delete themselves once done), the alarm volume held at 100 % while ringing (Android `AlarmRingService`, iOS `MPVolumeView` in `IosAlarmScheduler`; AlarmKit can't), volume keys swallowed while ringing on Android.
- M11 (DECISIONS §21): iOS rings alarms itself while OnCue runs in the background (`Platforms/iOS/IosAlarms.Background.cs`: silent mixable keep-alive loop, a takeover timer claims the ring 5 s ahead and cancels its AlarmKit alarm / notification, own sound with the volume held, "Tap to stop" nudges every 30 s, backup follow-ups kept ahead by a re-arm every minute, "OnCue was closed" on terminate). AlarmKit and chains stay the fallback when OnCue isn't running. Android brings the ringing screen back on top (`AlarmRingService.BringBackOnTop`, needs `AlarmPermission.AppearOnTop` = Display over other apps).
- M12 (DECISIONS §22): Dutch. `Strings.nl.resx` mirrors `Strings.resx` (a test checks keys and placeholders: **every new string needs a Dutch value too**). `AppLanguage` sets the process culture at start-up from `ILanguageStore` (MAUI Preferences / web localStorage via `window.ocLang`) and the device language; `LanguageService` switches it from Settings (new Core texts via `LocalizedTexts.ApplyTo`, re-arm, reload).
- AlarmKit (iOS 26+): `src/OnCue.AlarmKit/OnCueAlarmKit.swift` (C interface) → `build.sh` (`swiftc` → xcframework, CI only) → `Platforms/iOS/IosAlarmKit.cs` (P/Invoke) → `IosAlarmScheduler` (`Style`: system alarms or notification chains, per re-arm). Missions are enforced with follow-up alarms, not App Intents (DECISIONS §17). The Swift code can only be compiled by the iOS workflows.
- Work schedules: each is its own calendar (`SourceKind.WorkSchedule`); `WorkSchedule` (shifts per weekday, days off) → `WorkScheduleService` → one weekly `ManualEvent` per day through the manual-event pipeline. "May wake me" per day is that day's `SeriesOverlay.ExcludeFromWakeUp` (DECISIONS §18). Editor: `Pages/Calendars/WorkSchedulePage.razor`.
- Wake-up rules: `WakeUpPlanner` (pure: plan per rule/day → reconcile with stored alarms) → `WakeUpService` (settings document, debounced regeneration, notices) → `AlarmService.ApplyWakeUpAsync`. Generated alarms are `Alarm`s with `Date` + `WakeUp` link and stable slot ids; user edits are `WakeUpEdits` overrides (DECISIONS §15). Pages: `/settings/wakeup`, `/settings/wakeup/{id}`; shared alarm pickers in `Components/Alarms`.
- Alarms: `AlarmService` (Core) → `IAlarmScheduler` (`AndroidAlarmScheduler` + `AlarmRingService` / `IosAlarmScheduler` notification chains / `WebAlarmScheduler` test only). Missions: `MathMission`, `ShakeDetector`, `MissionResolver` in Core; `OcMathMission` / `OcMotionMission` in the UI. Ringing screen: `/ringing`.
- Reminders: `ReminderPlanner` → `ReminderService` → `INotificationScheduler`. Alarms reserve iOS slots via `ReminderService.ReservedForAlarms`.
- iPhone builds: GitHub Action `ios-sideload.yml` makes an unsigned `.ipa` (no Mac needed); `docs/ios-sideload.md`.
- Desktop (≥ 900 px, DECISIONS §19): `ShellService` (`IsWide` from matchMedia, keyboard shortcuts with page handlers asked first) → Calendar week view by default (`OcWeekTimeline`; Timeline/Day/Week/Month/Year switcher remembered per device in `CalendarViewState`, year grid `OcYearGrid`, DECISIONS §31; Timeline = `CalendarAgenda` (Core) → `OcAgenda`, DECISIONS §32), event details as a side panel (`OcSheet Side`), Today in two columns (container query). `AppShell` wraps pages in an `ErrorBoundary`.
- M15 (DECISIONS §23): accounts and sync. Server: `OnCue.Web/Accounts` (Identity on SQLite via EF Core migrations, bearer tokens for apps, HttpOnly cookie for the web, Google finished server-side with a one-time code to `oncue://auth`, `/api/sync` pull/push with per-account versions and newest-`updatedAt`-wins). Client: `OnCue.Core/Accounts` (`SyncingKeyValueStore` / `SyncingSecureStore` wrap the platform stores and fill `_outbox`; `AccountService` signs in, does the lossless first merge and the push/pull loop, then reloads `CalendarStore`, `AlarmService`, `WakeUpService`). Heads register stores via `AddOnCueStorage` and an `IAccountPlatform`. **A new persisted collection must be added to `SyncCollections` (or deliberately left device-local); devices fetch a newly synced collection once from the start (`AccountState.Collections`), and the server accepts unknown collection names, so the order of updating server and app doesn't lose data.** Deploy: `Dockerfile`, `deploy/` (VPS + Caddy) or `fly.toml` (Fly.io, one machine only), `docs/deploy.md`. End-to-end tests: `tests/OnCue.Web.Tests`.
- M19 (DECISIONS §24): the **Plan** tab. Core: `OnCue.Core/Planner` (`PlannerStore`: tasks, projects, notes, routines + per-day ticks, five synced collections; `PlanCalendar`: which projects/routines belong to a day, next class/shift; `QuickTaskParser`: day words, `#project`, `!`; `ProjectProgress`). UI: `Pages/Plan/*` (Plan, project, note, routine pages), `Components/Plan/*` (`OcTaskRow` linger-then-fold, `OcTaskCheck` sparks, `OcTaskCapture`, tiles, note cards, `OcPlanDay` on Today/Calendar, `OcEventTasks` in the event sheet), `Layout/TaskDetailSheet` + `RoutineSheet` (opened via `PlanSheetService`), styles in `css/plan.css`. A task's steps are the checkbox lines of its notes (`NoteDocument`).
- M19 addition (DECISIONS §25): project tags (`PlanTags`) and the Plan filter (`ProjectFilter`, `PlanFilterState`); quick add picks a project (folder button); `PlanRollover` / `PlanRolloverService` (started by `SyncCoordinator`) move unfinished day tasks back to their project when the work/school day ends (`CarriedOverFrom`; per project `StayOverdue`). **Source-generated JSON sets missing `init` properties to default, ignoring initialisers**: new fields need a false/null default or a null-safe getter.
- M20 (DECISIONS §26): backlogs. Per project `ProjectMode` Standard / Professional. Professional: `ProjectBoard` lanes (Backlog = `ColumnId` null, `PlanProject.Columns`, Finished = `CompletedAt`), fractional `Rank`, `TaskPriority`, `Points`; UI `OcBoard` / `OcBoardCard` + `initBoard` drag in oncue.js (touch after a 300 ms hold). Sprints: `Sprint` (synced `sprints` collection), `SprintMath` (burndown of the current scope, velocity), `OcSprintPanel`, `SprintEditorSheet`, `OcBurndown`. Notes link to tasks via `PlanTask.NoteIds` (`LinkedNotes` filters to existing notes in the same project). `/plan` shows Today or one project (`PlanFilterState.View`; Standard list = `OcProjectTasks`).
- M21 (DECISIONS §27): desktop and sprint feedback. Page widths via `NavItems.WidthClass` (`is-wide`, `is-full`). `DayLayout` cascades overlapping events that start ≥ 60 min apart; `TimelineStyle` places them on both timelines. `OcEventTaskMark` + `PlannerStore.EventTasks` on events. Closing a sprint snapshots it (`Sprint.Entries`, read through `PlannerStore.SprintTasks`); `ProjectBoard.WithoutHistory` keeps finished sprints off the board. `AppShell` closes the event/task/routine sheets when the path changes. **Explanations go behind an i (`OcInfo`, `Info` parameters), not as text under a control**; warnings, errors and live values stay visible.
- M22 (DECISIONS §28): icon pack v2 and motion. `OcAnimatedIcon` (`Loop`, or `PlayKey` that changes per event), `OcMark`, `OcButton Animated`, `OcIconButton Looping`, `OcListRow IconLoop/IconPlayKey`. `--pc` on an element sets a mark's colour; `plan.css` picks the mark's accent from it.
- M23 (DECISIONS §29): task reminders. `TaskReminder` on `PlanTask` (occurrences, early reminder, `ReminderRepeat`), `TaskRepeat` (ticking off makes the next task, in `PlannerStore.SetDoneAsync` / `MoveTaskAsync`), `ReminderPlanner` takes `TaskReminderCandidate`s, notification target `task:{id}`. UI: `OcReminderEditor`, `TaskReminderFormat`, `OcDatePicker` (use it instead of `<input type="date">` behind a label: that doesn't open on a computer).
- M24 (DECISIONS §30): phone feedback round 2. `EventOverlay` / `SeriesOverlay` got `Online` and `WakeLeadMinutes` (set through `EventActions.SetOnlineAsync` / `SetWakeLeadAsync`; `EventPresentation.Location(e, overlay, series)`); `WakeUpCandidate.LeadMinutes` overrides the rule. Alarm marks: `WakeUpService.MarkFor` → `OcEventAlarmMark`. `AlarmService.Next` feeds Today's Next alarm card. Wake-up days and rules live on `/alarms/automatic` (`AutomaticAlarmsPage`). `DescriptionText` (Core) parses event descriptions into text, links and dividers. Today shows `PlannerStore.Anytime` and `OcTodayNotes`. Keyboard: `--keyboard` (stable, moves the page) and `--keyboard-cover` (follows the iOS pan, for sheets).
- M25 (DECISIONS §33): alarms that are hard to silence: `RingGuard` (Core, the timing rules both phones share: alert again after 3 s, backup alarm, 30 min sound / 5 min rest, give up after 3 h), `AlarmService.ResumeRing` / `ScreenShowing` (a saved ring always comes back to its screen; `AppShell` ring banner), follow-ups every 20 s then every minute (`AlarmPlanner.FollowUpOffsets`, firsts before follow-ups), Android `AlarmRingService` saves the ring (`oncue_ring` prefs) and keeps a backup alarm, "Display over other apps" asked at the first alarm save (`AlarmAccessPrompt`, `AppearOnTopSheet`). Widgets: `OnCue.Core/Widgets` (`WidgetSnapshotBuilder` → `WidgetService` → `IWidgetHost`; `WidgetView` works out the relative texts at draw time; `AppLink` = `oncue://open/...` → UI `AppLinks` → `AppShell`). Android: `Platforms/Android/Widgets` (RemoteViews, fixed rows, `WidgetSchedule`, ticks via `WidgetActionReceiver`). iOS: `src/OnCue.Widgets` (SwiftUI extension, XcodeGen + `build.sh`, CI only; App Group `group.com.oncue.app`; ticks queued in `actions.json`; reload through `oncue_widgets_reload` in the AlarmKit bridge). **Widget colours, gallery strings and icons are generated:** run `python tools/gen-widget-resources.py` after changing `Widget_*Name/Description`, brand colours or those icons (`WidgetResourceTests` checks). **A change to `WidgetView` needs the same change in `WidgetLogic.swift`** (CI compares them with `Fixtures/expected.txt`).
- Open: everything on real phones (M3–M12, M15 and M19–M25 checklists); iOS has only run in the CI simulator; the Swift bridge compiles in CI but is untested on a device.

## Working rules (from the user)
- **Stop after each milestone for review.** At the end of a milestone:
  - build Android, iOS and web;
  - `dotnet test` passes;
  - add a CHANGELOG entry;
  - write a device checklist in `docs/test-checklists/`.
- **Don't upgrade .NET or swap templates without asking.** ASP.NET packages are pinned to 10.0.15 (security advisories on 10.0.12).
- Ask only questions that truly block you; decide the rest and record it in DECISIONS.md.

## Security (non-negotiable)
- The user's HR feed URL contains a personal token. Read it only from the `HR_ICS_URL` environment variable when a live check is needed. **Never commit, log, hard-code, or put it in tests or docs.** Tests use `tests/fixtures/hr-sample.ics` (anonymised).
- Subscription URLs live in the secure store only; the UI shows `host ••••` (`SafeUrl.Mask`). The web proxy logs the host only. M15: they also sync to the user's own server, encrypted with Data Protection before storage; never put one in the outbox, a log or an API error.

## Branding
- The OnCue brand kit is the source of truth for colours, fonts, logo, icons and app icons. Its files are in `branding/` (guide, boards, store assets) and `src/OnCue.UI/wwwroot/brand/` (`brand.css`, sprite, logos).
- `brand.css` is the only place with raw colour values. `css/tokens.css` maps them to semantic tokens.
- Primary is Cue Orange with **Midnight text on it (never white)**. Fonts are Outfit (display) and Inter.
- Icons: `IconData.Sprite` only (no third-party fallbacks); new icons are drawn in `branding/icon-pack-v2/source/icons_ui.py` and rebuilt with `build.py` (on Windows: `PYTHONUTF8=1`), then copied into the app. Animated icons: `OcAnimatedIcon` + `oncue-motion.css`; the rest state must equal the static icon (run `source/qa_endstate.py`). Project and routine marks: `OcMark` (emoji → `mark-*`; the emoji stays the stored value).

## Code conventions
- Core (`src/OnCue.Core`) stays platform-free and unit-tested. Time comes from `TimeProvider`, and tests use `FakeTimeProvider`.
- Platform features go behind interfaces in `OnCue.Core.Abstractions`, with MAUI and web implementations; `AddOnCueUi()` registers the shared services.
- UI components are `Oc*` in `src/OnCue.UI/Components`. Shared styles are global classes in `wwwroot/css/components.css`, because scoped CSS doesn't reach child components (use `::deep` under a scoped ancestor, or wrapper divs).
- Every user-facing string goes through `L["Key"]` in `Resources/Strings.resx`. No literals in markup. Native code outside DI uses `Strings.Get("Key")`.
- JS interop lives in `wwwroot/js/oncue.js` (sheets, wheel, keyboard, notes editor, downloads).
- Storage is generic `IKeyValueStore` documents via `CalendarStore` (in-memory cache, write-through). JSON is source-generated in `CoreJson`; register new types there.
- Manual events are serialised to iCalendar and expanded by the same importer and diff as subscriptions (DECISIONS §14).

## Build, run, test
```powershell
dotnet test --project tests/OnCue.Core.Tests
dotnet test --project tests/OnCue.Web.Tests                      # accounts + sync, real server (TestServer); icon list tests
dotnet run --project src/OnCue.Web --launch-profile http        # web at http://localhost:5016
dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release  # deploy to emulator/phone (Debug -t:Run skips the deploy)
dotnet build src/OnCue.App -f net10.0-ios -c Release             # compile check without a Mac (the .ipa comes from GitHub Actions)
```

## Gotchas learned the hard way
- Android: BlazorWebView's own back callback runs before `Page.OnBackButtonPressed`. `MainPage` registers an `OnBackPressedCallback` after it so sheets close first.
- Android target SDK 36 is edge-to-edge: system-bar and IME overlap reach CSS via `--native-inset-*` and `--keyboard` from `MauiSystemChrome`.
- External SVG `<use href="file.svg#id">` doesn't render in the Android WebView, so the icon sprite is inlined (`IconSprite`).
- SQLite `PRAGMA journal_mode` must be read with `ExecuteScalarAsync<string>`.
- `autofocus` doesn't work after in-app navigation; use `focusSelector` from oncue.js.
- Directive attributes like `@onkeydown` / `@onfocusout` can't go on components; add an `EventCallback` parameter instead.
- A page's `::deep .x` rule only matches under an element the page itself renders. Pages whose top level is only components (`OcCard`, `OcListGroup`) need a root `<div>` (see the Alarms and wake-up pages).
- The Bash tool fails on heredocs containing an odd number of apostrophes; write scripts with the Write tool instead.
- Windows PowerShell 5.1 `Get-Content`/`Set-Content` read BOM-less UTF-8 as ANSI and write a BOM: a round trip garbles `→`, `·`, `…`. Edit with the Edit tool or `sed` in Bash.
- A sheet drag must not start inside anything that scrolls by itself (wheels, swipe rows): `initSheet` checks `insideScroller`. On iOS the sheet and the wheel otherwise move together.
- `.oc-info-row` is a grid of exactly title, i button, rest: put `OcInfo` directly after one title element.
- `container-type` on a wrapper adds layout containment: fixed-position sheets inside it would position against the wrapper. Keep containers away from anything that renders an `OcSheet`.
- The first Ical.Net/NodaTime pass is slow on phones; it's warmed up off the UI thread at start-up (`SyncCoordinator`).
- JS interop: passing an `object[]` as the only argument to `InvokeVoidAsync` spreads it into separate JS arguments. Cast it to `object`.
- Static JS modules are fingerprinted through the import map (`./js/notify.js` → `./js/notify.<hash>.js`); to poke a module from DevTools, import the mapped URL or you get a second instance.
- Every Release `-t:Run` deploy reinstalls the Android app and wipes its data (onboarding again).
- Over adb, the time wheel takes arrow keys (tap the column, then `input keyevent 20`); uiautomator can't see most WebView text, so tap by coordinates.
- The status-code pages middleware re-executes empty 4xx answers as the not-found page; it's switched off under `/api` (Program.cs), or a 401 on a POST becomes a 400.
- When Visual Studio runs OnCue.Web (Debug), `bin/Debug` is locked: build/test with `-c Release`. `dotnet ef migrations add <Name> --configuration Release -o Accounts/Migrations` from `src/OnCue.Web`.
- The built-in preview browser auto-denies notification permission; to test web reminders there, stub `Notification.permission` and `ServiceWorkerRegistration.prototype.showNotification` in the page (a full reload drops the stub, so navigate in-app).
