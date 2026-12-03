# M24: Phone feedback, round 2 (plan)

Planned 2026-12-03 from the user's iPhone feedback. **Done in M24** (CHANGELOG, DECISIONS §30). Branch `milestones-1-3` (fast-forwarded to `main` at b591b45).

Eight parts. Parts 1–3 and 8 are small fixes that don't depend on anything else (part 8 only touches the keyboard and notes code in `oncue.js`). Parts 4–5 change the Alarms and Today pages. Parts 6–7 add the new data (online, an alarm lead time per event or series) and the UI on top of it. Do them in this order: part 5a uses the alarm data, and part 7 reuses the "this one / whole series" pattern from part 6.

---

## 1. The page change covers the tab bar for a moment

**Cause.** `beginViewTransition` (`wwwroot/js/oncue.js`) names `.oc-page` `oc-page` while a transition runs. A named element is drawn in the view-transition layer, on top of the root snapshot, and the root snapshot holds the fixed tab bar and the +. `oc-page-in` slides the new page up from 10 px (`--dur-slow`), so for that time the page is painted over the tab bar.

**Fix.**
- In `beginViewTransition`, also name `.oc-tabbar` (`oc-tabbar`) and `.oc-shell-fab` (`oc-fab`), and clear the names in the same `finally`. Both come after `<main>` in the DOM, so their groups are painted above the page.
- `base.css`: `::view-transition-group/old/new(oc-tabbar | oc-fab) { animation: none }`, and hide `-old`, so the new active tab shows straight away.
- A captured element can't blur what's behind it, so the tab bar's `backdrop-filter` is lost in the snapshot. While a transition runs (an `oc-vt` class on `<html>`, set by the same function), the tab bar gets a solid background: new token `--color-chrome-solid` in `tokens.css`, mapped from the existing brand values, not raw colours.
- Desktop is unaffected: the tab bar is `display: none` from 900 px, and the browser ignores a name on a hidden element.

**Check.** Web preview at 375×812. Slow the animation down for the test (set `--dur-slow: 3s` with javascript_tool), take a screenshot in the middle of a tab change, and confirm the tab bar stays on top.

## 2. The now-line goes under events (Calendar)

**Cause.** `TimelineStyle.Place` gives every event `z-index: 1–3` (cascaded layers). `.oc-timeline-now` has no z-index, so events are painted over it. This happens in every browser; it shows on the iPhone because phones use the day timeline. In the week view `.oc-week-now` is `z-index: 4`, the same as a hovered event.

**Fix** (`components.css`): `.oc-timeline-now` and `.oc-week-now` get `z-index: 5`, plus a 1 px halo in `--color-bg` so the line stays readable over an orange event. `pointer-events: none` stays, so taps still reach the event under the line.

## 3. Event description: text runs out of the box, links aren't clickable

**Cause.** `.detail-description` (`EventDetailSheet.razor.css`) is `white-space: pre-wrap` with no break rule, so long URLs and the Teams `____` line can't wrap.

**Fix.**
- Core, pure: `OnCue.Core/Calendars/DescriptionText.cs` splits a description into parts:
  - `Text`;
  - `Link(Url, Host)`: bare `http(s)://…`, and Outlook's `label<https://…>` form (the brackets are dropped and the label stays as text). Trailing `.,;:)>` is trimmed. Only http and https become links (never `javascript:` or `file:`). The host is shown without `www.`;
  - `Divider`: a line of 5 or more `_`, `-` or `=`.
- UI: the sheet renders these parts. A link shows only its domain (`teams.microsoft.com`) with a small external-link icon, as `<a target="_blank" rel="noopener noreferrer">` with an aria-label "Open teams.microsoft.com". A divider is an `<hr>`.
- CSS safety net: `overflow-wrap: anywhere; min-width: 0` on `.detail-description`, for any other long word.
- Phones: BlazorWebView opens other hosts in the system browser by default (the HR manual link in `HrPresetForm` already relies on this). A Teams link then opens the Teams app if it's installed. Check on both phones.
- Tests: `DescriptionTextTests`, using a **made-up** Teams-style invitation. The repository is public, so no real meeting ids or passcodes.

## 4. Alarms page: your own alarms first

- `AlarmsPage.razor`: the wake-up block moves out (the promo card, the cards per day, the "Your alarms" header). In its place, directly under the page header, goes one compact row, **Automatic alarms**, with a live value: "Next: Tuesday 07:15", "None this week", "Vacation", or "Set up" when there are no rules. Tapping it opens the new page.
- New page `Pages/AutomaticAlarmsPage.razor`, `/alarms/automatic` (`BackHref="alarms"`). It holds the cards per day from the Alarms page (each day's toggle, and a tapped time opens that alarm's editor), a **Rules** row that goes to `settings/wakeup`, and the intro with "Add rule" when there are no rules yet. Its CSS moves over from `AlarmsPage.razor.css`. The Alarms tab stays active, because `NavItems` matches it by prefix.
- **The iPhone text "Leave OnCue open in the background…" goes** (`Alarms_IosSystemNote`, `Alarms_IosNote`). DECISIONS §27 had kept it always visible ("missing it means a missed alarm"). Because the user asked for it to go, the text moves behind an i in the page header (`OcInfo` in `Actions`): still there, no longer on top. Record this as a change to §27.

## 5. Today

### 5a. "Tomorrow" becomes "Next alarm"
- Core: `AlarmService.NextAlarm()` returns `NextAlarm(Alarm Alarm, DateTimeOffset At)?`, the earliest `NextRing` across enabled alarms (your own, quick and wake-up alarms). For a wake-up alarm the card also shows the rest of that day's series (`WakeUpService.AlarmsFor(link.Day)`).
- The card replaces "Tomorrow" in `today-side` (`TodayPage.razor`). Its title is "Next alarm · Today / Tomorrow / Tuesday", from a new `UiFormat.AlarmDay`: Today, Tomorrow, the weekday within 6 days, otherwise a short date ("Tue 15 Dec"). The day is the day the alarm **rings**: a wake-up for a 00:30 event rings the evening before.
  - **Wake-up alarm:** the times as chips (as now), "Your day starts with {event} at 09:00" plus the place, and **Skip {day}** (`WakeUp.SetSkipAsync(link.Day)`, with an Undo toast).
  - **Your own alarm:** the time, its label, "rings in 3 h 20 min", and **Skip once** (`AlarmService.SkipNextAsync`).
  - **A skipped day before the next alarm:** a line "Tuesday skipped · Undo", so a skip can still be undone after the toast is gone.
  - **No alarm:** "No alarms set", then "Set up wake-up alarms" (no rules yet) or "New alarm".
- The line "Nothing planned tomorrow. Sleep in." goes. `Today_Tomorrow*` strings that are no longer used are removed from both resx files.
- On the web (`!CanRingAlarms`) the card stays: the alarm rings on the phone, and the data arrives through sync.

### 5b. General tasks
- `OcPlanDay` with `Full` (Today only, not the Calendar's day block) also shows `Planner.Anytime()`, the open tasks without a day or project, as an "Anytime" list under today's tasks. It shows the first 5, then "+3 more", which opens `/plan`. Ticking a task off works as everywhere else (`OcTaskRow`).

### 5c. Notes
- New `Components/Plan/OcTodayNotes.razor`, a **Notes** section. Pinned notes come first, then the most recently changed general notes; project notes appear only when pinned. Up to 4, as `OcNoteCard`: a horizontal strip on phones (like the routine strip), a grid on desktop. It has an **All notes** link to `/plan` and **+ New**, which works like Plan's `NewNoteAsync`: it makes a note and opens `plan/notes/{id}`. With no notes the section isn't shown; Plan has the empty state.
- Core: `PlannerStore.NotesForToday(int max)`, with a test for the order, the limit and pinned project notes.
- Position: in `today-side`, under Next alarm. That is the right-hand column on a desktop and comes after the schedule on a phone.

## 6. Mark an event as online (this one or the whole series)

- **Model.**
  - `EventOverlay.Online`, a `bool?`: null follows the series or the feed, true means online this time, false means in person this time.
  - `SeriesOverlay.Online`, a `bool`.
  - Update both `IsEmpty` checks, or an overlay that only says "online" gets deleted.
  - Overlays and series overlays already sync, so nothing changes in `SyncCollections`. Null and false defaults are safe with source-generated JSON (§25 gotcha).
- **One location everywhere.** `EventPresentation.Location(e, overlay, series)`: online wins over a room override, and the corrected room is kept for when it's switched back. `CalendarStore.LocationFor` passes the series overlay. The direct calls in `WakeUpService.Candidates`, `ReminderService` (two) and `EventSearch` move to the same overload, so wake-up alarms, reminder texts ("Online" instead of the room) and the badges all agree.
- **Wake-up.** The planner needs nothing new: a first event that is online already uses the rule's `OnlineLeadMinutes`. If the rule has no online time, the sheet says the alarms stay the same and links to the rule ("Set a time for online days").
- **Sheet.** An **Online** toggle (globe icon) in the location block, with the This one / Whole series choice. It follows the same pattern as `SetWakeExclusionAsync`: the setting lives in one place, and the other scope is cleared. New method: `EventActions.SetOnlineAsync(e, online, wholeSeries)`.
- Typing "online" as the room keeps working.

## 7. Alarms on events: see them and change them

### 7a. Marks on events
- Core: `WakeUpService.AlarmMarks(DateOnly from, DateOnly to)` gives, per event id, the first ring time, the number of alarms, and whether they're all off or the day is skipped.
  - Inside the 7-day horizon it reads the stored alarms (`AlarmsFor`), so the user's edits are included.
  - Beyond the horizon it uses `WakeUpPlanner.Plan` over that range: planned, not armed yet, so next month's Mondays get a mark too. `Plan` gets an optional day range; today + `DaysAhead` stays the default.
  - The result is cached per range and refreshed on `WakeUp.Changed` and `Store.Changed`.
- UI: `Components/OcEventAlarmMark.razor`, built like `OcEventTaskMark`. It shows an alarm icon with "07:15", only the icon on short events, and a dimmed `alarm-off` when the day is skipped or its alarms are off. It goes on `OcDayTimeline`, `OcWeekTimeline` and `OcEventCard` (Today's agenda, the Calendar list, search).

### 7b. Changing the alarm
- **Model.** `EventOverlay.WakeLeadMinutes` and `SeriesOverlay.WakeLeadMinutes`, both `int?` and clamped to the rule limits. Update `IsEmpty`.
- **Planner.**
  - `WakeUpCandidate` gets `LeadMinutes`: the event's value, otherwise the series', otherwise null. When it's set, `WakeUpPlanner.Times` uses it instead of `rule.LeadFor(online)`.
  - The earliest-time guard, the number of alarms and the gap still come from the rule.
  - The user's edits to single alarms (`WakeUpEdits`, `ShiftMinutes`) still apply on top. Slot ids don't change, so those edits are kept.
- **Sheet.** A new **Wake-up alarm** section, shown when the event is its day's first event or has a lead time or exclusion of its own. It replaces the "Don't wake me" toggle under Options and contains:
  - the day's times as chips. Tapping one opens that alarm's editor, which already lets you change one alarm only (sound, mission, time);
  - "Wake me [1 h 15] before" (`OcStepper`, steps of 5 minutes) with This one / Whole series, and "Back to the rule" when it's overridden;
  - the "Don't wake me for this" toggle and its scope, moved here from Options;
  - when the event is online, a line with the time that applies ("Online: 30 min before, from the rule").
  - New method: `EventActions.SetWakeLeadAsync(e, minutes?, wholeSeries)`.
- **Not in this milestone:** an alarm for an event that isn't the first of its day. Only first events ring now, so that would be a new kind of alarm. It can be a later milestone.

## 8. Scrolling a note while the keyboard is up glitches

**Cause.** This comes from reading the code; it hasn't been reproduced on a phone yet, and only a phone can show it.
- `initKeyboard` (`oncue.js`) also listens to the `visualViewport` `scroll` event, and `updateKeyboard` works out the keyboard as `innerHeight − vv.height − vv.offsetTop`. On iOS the visual viewport pans while you scroll with the keyboard up, especially at the ends where the page bounces. So `offsetTop` changes, and `--keyboard` changes with it, many times during one scroll.
- Every change does two things:
  - `html.has-keyboard .oc-main` changes its bottom padding, so the page's height changes under your finger. `has-keyboard` can also switch off when the value drops below 80 px.
  - `revealInput(focused)` runs again. A note's textarea is taller than the visible area, so it scrolls back to the note's **start** (`scrollIntoView({ block: "start", behavior: "smooth" })`). That pulls the page back while you're scrolling.
- The note in the event sheet is affected too: the sheet's `height` and `bottom` both use `--keyboard`, so the whole sheet resizes during a scroll.
- A smaller one: on every keystroke `autosize` sets the textarea's height to `auto` before measuring it. For that moment the page is shorter, the browser can clamp the scroll position, and the page jumps while you type.

**Fix** (`oncue.js`, the keyboard and notes sections, plus the sheet rule in `components.css`):
- **A stable keyboard height:** `--keyboard` becomes the keyboard's own size, `innerHeight − vv.height`, still combined with Android's native IME value. It updates on `visualViewport` `resize` only. Changes under about 40 px (the iOS suggestion bar) are ignored, except opening and closing. The page padding, `has-keyboard`, the sheet's `height` and `revealInput` all use this value.
- **The pan-following value stays only for a sheet's `bottom`**, as a separate `--keyboard-cover` (the old formula), updated once per frame. A pan then moves the sheet along with what you see, without resizing it or re-running `revealInput`.
- `revealInput` runs only when the keyboard **opens** or focus moves to another field, not on every height change.
- **Tall fields aren't scrolled:** a field taller than the visible area is left alone, and the browser keeps the caret in view as you type. Scrolling such a field to its start is what pulls the page back.
- **`autosize` keeps the scroll position:** it reads the scroller's `scrollTop` before measuring and writes it back after. It only changes the height when `scrollHeight` actually differs.
- **Sheet drag:** check that a vertical drag on a focused note in the event sheet scrolls the sheet's content and doesn't move the sheet (`initSheet` / `insideScroller`).

**Check.** The web preview can't show an on-screen keyboard, so this is checked on the phones, for a long note on the note page and in the event sheet:
- with the keyboard up, scroll up and down to both ends;
- type at the bottom of the note.

It goes on the iPhone checklist. Android should behave as before, because its native IME value doesn't pan.

---

## Tests (xUnit, `tests/OnCue.Core.Tests`)
- `DescriptionTextTests`: bare links, `label<url>`, trailing punctuation, dividers, links that aren't http(s), long text.
- Next alarm: your own alarm vs a wake-up alarm, disabled alarms, skip once, quick alarms, the day it rings vs the event's day.
- `EventPresentation`: online on the event vs the series, a room override kept underneath.
- `WakeUpPlanner`: lead time from the event, then the series, then the online time, then the rule; the earliest-time guard still applies; an event marked online uses the online time.
- `WakeUpService.AlarmMarks`: inside and beyond the horizon, a skipped day.
- Overlays: `IsEmpty` with the new fields; an old document (without the fields) still reads.
- `PlannerStore.NotesForToday`.
- Every new string has a Dutch value (the existing resx test).

## Finishing the milestone (working rules)
- Build Android, iOS (compile check) and web; `dotnet test` passes for both test projects.
- Web preview at phone width: screenshots of the transition, the now-line, the description, Today, Alarms, and the calendar marks and sheet.
- CHANGELOG "Milestone 24", DECISIONS §30 (including the change to §27), SPEC §11 item 24, CLAUDE.md "Where things stand", and `docs/test-checklists/m24-phone-feedback-2.md`. Its iPhone items: the transition no longer covers the tab bar, the now-line in the day view, a Teams link opens, the next-alarm card after a skip, an event marked online moves the alarm on the phone, and a long note scrolls smoothly with the keyboard up (note page and event sheet).

## Risks
- An older app on another device that saves an overlay drops the new fields, as with earlier additions. Update both phones together.
- View transitions run only on iOS 18+ and recent Android WebViews. Older ones change pages without the animation, and this fix doesn't affect them.
