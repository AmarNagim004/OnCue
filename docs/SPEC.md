# OnCue: product spec (original brief)

This is the brief the app is built from, kept verbatim so any session or device can work from it.
Where the project has since decided differently, `DECISIONS.md` wins, and it records why. For example:
- **§9 Branding (temporary)** is superseded by the real OnCue brand kit (M2; see `BRANDING.md` and `branding/`).
- **§2 Android WorkManager** became JobScheduler (DECISIONS §7).

---

# Role & goal
You are a senior .NET / Blazor / .NET MAUI engineer with a strong eye for product and UI design. Build a polished, mobile-first calendar + alarm app for iOS, Android and web on top of the existing Blazor solution in this repository. The phone experience is the main product; web must also look great.

## 0. Before writing any code
1. Explore the solution and give me a short report: projects, target frameworks/.NET version, how UI is shared between MAUI and web (ideally a shared Razor Class Library used by a .NET MAUI Blazor Hybrid app and a Blazor Web App), render modes, existing packages.
2. If the structure doesn't support "one shared UI, three platforms", propose the minimal restructuring and wait for my OK. Don't upgrade .NET or swap templates without asking.
3. Propose a milestone plan (see §11) and list only the questions that truly block you. Decide everything else sensibly and record it in DECISIONS.md.

## 1. Architecture
- Core class library (no MAUI/browser dependencies, fully unit-testable): models, ICS parsing, location parsing, reminder scheduling, wake-up rules, sync/diff logic.
- Shared RCL: all pages, components, CSS, JS interop.
- Platform services behind interfaces, e.g. ICalendarFetcher, IEventStore, ISecureStore, INotificationScheduler, IAlarmScheduler, ISensorService (shake/steps), IHaptics, IFileImport. Implement for Android, iOS and web; web gets graceful "available in the mobile app" implementations where a feature can't work.
- Local-first, no accounts in v1. MAUI: SQLite. Web: IndexedDB via a small JS interop layer (or the existing backend if there is one; tell me which). Keep the data layer ready for a sync backend later.
- Web CORS: fetching third-party ICS URLs from the browser will fail. Add a minimal proxy endpoint in the web host: http/https only, block private/loopback IP ranges (SSRF), timeout, max ~5 MB, never log full URLs or tokens.

## 2. Calendar import & sync
Sources:
- Subscription links: https:// and webcal:// (convert to https). Covers Google "secret address in iCal format", Outlook published ICS, iCloud public calendars, school/work feeds.
- Files: .ics/.ical (RFC 5545), .vcs (vCalendar 1.0), .csv (Google/Outlook export, with a column-mapping step when headers are unknown).
- Register the app on Android and iOS to open .ics files and webcal:// links (share sheet / "Open with").
- Hogeschool Rotterdam preset: a card that explains how to get the personal link, links to https://hint.hr.nl/nl/HR/english/services/ict/it-manuals/add-schedule-to-your-calendar/ (behind HR login, don't scrape it), offers a paste field with clipboard detection, validates the pattern https://mobile-web.hr.nl/icalendar/calendar.ics?token=..., and enables the HR location parser (§4).

Parsing (Ical.Net, latest stable): VTIMEZONE/TZID and DST, RRULE/EXDATE/RECURRENCE-ID, folded lines, escaped commas, STATUS:CANCELLED, all-day events including the non-standard DTSTART;TZID=...;VALUE=DATE used by the HR feed. Be lenient: a broken event is skipped and logged, never fails the import.

Sync:
- Per source: name, color, enabled, refresh interval (default 6 h + on app open + pull-to-refresh), subtle last-sync status.
- Use ETag / Last-Modified when the server supports them. Background refresh: Android WorkManager, iOS BGAppRefreshTask (best effort).
- Match events by UID + RECURRENCE-ID. Check whether the HR feed keeps UIDs stable between fetches; if not, fall back to a composite key (summary + start + course code).
- User data (notes, colors, reminder overrides, hidden flag, wake-up exclusions) lives in a separate overlay keyed by that identity and must survive every sync. If an event disappears upstream, keep its overlay for 30 days so it returns if the event reappears.
- Subscription URLs contain secret tokens: MAUI SecureStorage, never logged, masked in the UI (host + "••••").

## 3. Events & notes
- Manual events: title, start/end or all-day, location (room + floor fields), color, recurrence (none/daily/weekly/custom), reminders, notes.
- Every event (imported or manual) can have notes: light rich text (bold, lists, checkboxes), autosave, indicator on the event card. Imported events are read-only apart from overlay data.
- Search across titles, locations and notes. Export manual events to .ics.

## 4. Room & floor parsing (HR feed)
Real LOCATION formats:
- H.3.312 → building H, floor 3, room 312
- WD.04.002 (Wijnhaven 103) → building WD, floor 4, room 002, address "Wijnhaven 103"
- WN.05.025 (Wijnhaven 99), LZ.04.320
- H.5.314-T60 → suffix after "-" is a variant; show it, ignore it for the floor
- Multiple rooms, comma-separated: H.1.114,WD.04.002 (Wijnhaven 103) → show every room with its floor
- ONLINE → online event; n.v.t. → no location
DESCRIPTION follows "Course name (COURSECODE)", then teacher(s), then room(s): extract the course code as a chip, show the rest as-is.
Implement a pluggable ILocationParser per source (HR parser + generic fallback that shows the raw text). Floor 0 → "Ground floor". Users can override room/floor on any event.

## 5. Reminders (local notifications)
Scheduled local notifications on the device; no server push in v1. Use Plugin.LocalNotification (or Shiny if you have a good reason).
- Defaults per calendar + per-event override: any combination of offsets (5/10/15/30/60 min, 1 day, custom).
- Repeating reminders: "repeat every X min, N times, until I tap Got it".
- Content always includes room, floor and address when known, e.g. title "Web App. Development in 15 min", body "WD.04.002 · Floor 4 · Wijnhaven 103". Multiple rooms: "H.1.114 (floor 1) or WD.04.002 (floor 4)". Online: "Online".
- Actions: Snooze 5 min, Got it, Open.
- iOS allows 64 pending local notifications: schedule a rolling window and reschedule after every sync, app open, edit and background refresh. Alarms take priority over reminders.
- Android 13+ POST_NOTIFICATIONS; separate channels for Reminders and Alarms. Quiet hours option.
- Web: Notifications API + service worker while the site/PWA is open, and tell users reliable reminders need the mobile app.

## 6. Alarms (Alarmy-style)
An alarm can't be dismissed until its mission is completed.
- Settings: time, label, repeat days, sound (bundled set, gradual volume increase), vibration, snooze (on/off, length, max count), mission + difficulty, "Test alarm" preview.
- Missions as IMission plugins so more can be added later (QR/barcode, typing a phrase, memory game):
  - Math: easy/medium/hard, 1–10 problems, custom large number pad, wrong answer → haptic + shake animation + new problem.
  - Shake: shake N times with an animated progress ring; accelerometer with tuned threshold and debounce.
  - Steps: walk N steps. Android step detector/counter (ACTIVITY_RECOGNITION), iOS CMPedometer (NSMotionUsageDescription). If unavailable or denied, fall back to math and say why.
  - During a mission the sound may lower, but returns to full volume after 20 s of inactivity.
Android:
- AlarmManager.setAlarmClock. Permissions: USE_EXACT_ALARM / SCHEDULE_EXACT_ALARM (check canScheduleExactAlarms), USE_FULL_SCREEN_INTENT (Android 14+: check canUseFullScreenIntent and deep-link to the setting), POST_NOTIFICATIONS, WAKE_LOCK, RECEIVE_BOOT_COMPLETED, VIBRATE, FOREGROUND_SERVICE with the correct Android 14+ type.
- Ringing: foreground service plays sound with alarm audio attributes; a full-screen intent opens the mission screen over the lock screen (show when locked, turn screen on). Leaving the screen doesn't stop the sound and the screen comes back. It must appear within ~2 s from a cold start.
- Re-register alarms on BOOT_COMPLETED, TIME_SET, TIMEZONE_CHANGED, MY_PACKAGE_REPLACED. Detect battery optimisation and guide the user to exempt the app.
iOS (design around platform limits and be honest about them in the UI):
- iOS 26+: use AlarmKit (breaks through silent mode and Focus). First check whether the current .NET iOS SDK exposes AlarmKit; if not, wrap it in a small Swift framework and bind it with .NET MAUI Native Library Interop (slim binding). Add NSAlarmKitUsageDescription.
- iOS doesn't allow blocking the system Stop button, so emulate Alarmy: if an alarm is stopped without the mission completed, immediately schedule a follow-up alarm 1 min later (use AlarmKit's stop/secondary intents if possible) and keep chaining until the mission is completed in the app. The secondary button opens the mission.
- Older iOS: fallback chain of time-sensitive notifications with a custom sound (≤30 s) every minute until the mission is done.
Web: alarms can be viewed and configured; ringing is mobile-only, and the UI says so.

## 7. Automatic wake-up alarms (first event of the day)
Wake-up rules (one or more):
- Enabled, days of week, which calendars count.
- First alarm X min before the first event, N alarms, M min apart (e.g. 60 min before, 5 alarms, 5 min apart → 08:00–08:20 for a 09:00 class). Mission and sound per rule, with an option to require the mission only on the last alarm.
- Ignore: all-day, cancelled and hidden events; events with location "n.v.t."; titles matching user keywords (the HR feed contains placeholder reservations); individual events or series excluded via "Don't wake me for this".
- Optional different lead time for ONLINE events. Guard rails: earliest allowed time (e.g. never before 05:30), "Skip tomorrow", vacation mode.
- Generated alarms are tagged automatic, linked to their event, idempotent (never duplicated), and recomputed for the next 7 days after every sync, edit or rule change. If tomorrow's first event moves or is cancelled, update the alarms and send a quiet notification ("Tomorrow now starts at 11:00, alarms moved"). Manual edits to a generated alarm are kept as overrides.

## 8. Design & UX
- Feel: premium, calm, a bit playful, on par with the best iOS apps. Build our own design system; no off-the-shelf UI kit for visible components.
- Design tokens in one place: colors, radii, spacing, shadows, typography (bundled variable font, tabular numbers for times), motion durations/easings. Light, dark, follow system.
- Screens:
  - Onboarding: three short animated steps (welcome → add calendar with HR preset → permissions with our own explainer screens before system prompts).
  - Today: hero "Next up" card with live countdown and room/floor badge, today's timeline with now-line, tomorrow's wake-up summary (first event, room/floor, alarm times).
  - Calendar: swipeable week strip with snapping, day timeline (overlapping events side-by-side), month view with dots; tapping a day animates into the day view.
  - Event detail: draggable bottom sheet with snap points (peek/half/full), notes, reminder chips.
  - Quick add: floating button → bottom sheet with a custom time-wheel picker and smart defaults.
  - Alarms: large time cards, animated toggles, mission icons, "rings in 7 h 32 min".
  - Ringing/mission screen: full-bleed animated gradient, huge clock, big touch targets, success celebration.
  - Settings: calendars, reminder defaults, wake-up rules, appearance, about.
- Motion: spring-like easing (CSS linear()), animate only transform/opacity, staggered list entrances, shared-element-style transitions (View Transitions API where supported, fallback otherwise), custom pull-to-refresh, skeleton loaders. Respect prefers-reduced-motion.
- Haptics on toggles, snaps and mission success/failure (MAUI HapticFeedback via JS interop, no-op on web).
- Mobile details: safe-area insets (viewport-fit=cover), 44 px touch targets, primary actions within thumb reach, no text selection or callouts on UI chrome, keyboard never covers inputs, Android back closes sheets first.
- Web ≥ 900 px: sidebar navigation, week view + detail side panel, hover states, keyboard shortcuts (t = today, n = new event, ←/→).
- Performance: smooth on a mid-range Android phone, virtualized long lists, fast startup to Today.
- Accessibility: WCAG AA contrast, screen-reader labels, dynamic font scaling. All strings in resource files (English now, ready for Dutch).
- A /dev/components gallery page (debug builds only) showing every component in every state.

## 9. Branding (temporary)
The real logo and theme colors come later, so swapping must be trivial:
- A simple placeholder logo as a single SVG (e.g. a rounded-square calendar with a small sunrise/alarm accent).
- That one source feeds the in-app logo component, MAUI app icon (MauiIcon), splash screen (MauiSplashScreen) and web favicon/PWA icons.
- All brand colors as tokens in one brand stylesheet; no hard-coded colors anywhere else.
- App name as a working title in one constant/resource.
- BRANDING.md listing exactly which files to replace and the required sizes/formats.

## 10. Security & test data
- My HR feed URL contains a personal token. If you need the live feed (e.g. for the UID stability check), read it from the HR_ICS_URL environment variable. Never commit, log or hard-code it, and never put it in tests or docs.
- Create an anonymised fixture .ics (fake names, fake UIDs) that mirrors the real feed's structure, including every LOCATION format from §4.

## 11. Milestones (stop after each one for my review)
1. Foundation: structure, tokens, core components, navigation shell, placeholder branding, component gallery.
2. Import & sync: sources, parsing, storage, HR preset + location parser, Today and Calendar views with real data.
3. Events & notes: manual events, detail sheet, notes, search.
4. Reminders: notifications with room/floor, repeating reminders, rolling scheduling.
5. Alarms: full Android implementation with missions, then iOS (AlarmKit + fallback).
6. Wake-up rules.
7. Real iOS alarms with AlarmKit: replace the notification-chain fallback on iOS 26+ so alarms behave like the Clock app (ring through silent mode and Focus, full-screen alarm UI on the lock screen, system Stop/Snooze, and the mission enforced through AlarmKit's intents). Keep the chain only for iOS < 26. See §6 and DECISIONS §10.
8. Work schedule calendar: in Settings → Calendars, add a calendar by hand (e.g. a work week): pick the days and the start and end times per day (with a name and optional place), and choose per day whether it may trigger wake-up alarms. Its events feed Today, Calendar, reminders and wake-up rules like any other calendar.
9. Polish: animations, empty/error states, accessibility, performance, desktop web layout.

Added after the first iPhone builds (the user's requests):

10. Phone feedback: swipe rows, the + menu with quick alarms, the alarm volume held while ringing.
11. Ringing like Alarmy: iOS rings alarms itself while OnCue runs in the background (volume held, stays on top); Android brings the ringing screen back on top.
12. Dutch: every string in Dutch; the device language decides the default, with a language choice in Settings.
13. More missions: scan a QR code or barcode, type a phrase, a memory game.
14. Edit one occurrence of a repeating event (move, retime or change just that one), next to "the whole series".
15. Accounts and sync: sign in and keep calendars, events, notes, alarms and settings in sync across devices (needs a backend).
16. Web push: reminders on the web even when the site is closed.
17. Calendar sharing: share a calendar (or a work schedule) with someone else.
18. Write back to Google and Outlook: events made in OnCue go to the user's Google or Outlook calendar.
19. Plan: to-dos, notes and projects for work and school (progress per project, deadlines, links to the timetable or work schedule), general notes, and routines (checklists that come back on chosen days or on the days a calendar has events).
20. Backlogs: Standard and Professional projects, a board with lanes, sprints with a burndown.
21. Desktop and sprint feedback: page widths, overlapping events readable, task marks on events, sprint history.
22. Icons and motion: OnCue's own icon pack v2 and its animations.
23. Task reminders: reminders and repeats on tasks, as in a phone's Reminders app.
24. Phone feedback, round 2: alarm marks on events and their alarm changed per event or series, events marked online, the next alarm, tasks and notes on Today, automatic alarms on their own page, readable descriptions with links, and fixes (page change over the tab bar, the now-line, scrolling with the keyboard up).
25. Widgets and alarms that are hard to silence: home-screen widgets on both phones (Up next with the room, Next alarm, Tasks with a check to tick one off), links from a widget into the app, and alarms that come back when they're stopped, swiped away or turned down before the mission is done.
26. Phone feedback, round 3: alarms through the phone's speaker (also with headphones or AirPods connected), where the last alarm's sound went, Stop on the iPhone's system alarm opens OnCue, and widget App Group status.
27. Custom alarm sounds and vibration: import an MP3, or the sound of a video (MP4, MOV) as MP3, or a link (YouTube, SoundCloud, a file on the web, converted by the user's OnCue server) as an alarm sound, on iOS, Android and the web; vibration patterns like Alarmy's (Heartbeat, SOS, Rising…).
28. Wake-up check: a few minutes after an alarm is stopped, "Are you awake?"; without an answer within 2 minutes the alarm rings again (per alarm and per automatic-alarm rule).
After each milestone: builds for Android, iOS and web; tests pass; a short changelog; and a manual test checklist for physical devices (alarms and notifications must be tested on real phones).

## 12. Tests (xUnit)
ICS parsing (folded lines, escaped commas, TZID + VALUE=DATE all-day, DST weekends in late March/October, recurrence + exceptions, cancelled events), location parser (every format in §4 + garbage input), reminder scheduling (rolling window, 64-limit, priorities), wake-up rule generation (exclusions, moved/cancelled first event, idempotency, earliest-time guard), sync diff with overlay preservation.

## 13. Out of scope for v1
Accounts and cross-device sync, writing back to Google/Outlook, web push, calendar sharing. Design so these can be added later.
(Now planned as milestones 15–18 at the user's request.)
