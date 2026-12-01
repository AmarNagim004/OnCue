# Changelog

## Milestone 4: Reminders (2026-12-01)

### Reminders on the phone
- **Local notifications** before your events (Plugin.LocalNotification 14.2), with where to go in the text:
  title "Web App. Development in 15 min", body "WD.04.002 · Floor 4 · Wijnhaven 103". Several rooms: "H.1.114 (floor 1) or WD.04.002 (floor 4)". Online: "Online". Room corrections are used. Without a location the body shows the time.
  Longer lead times name the time instead ("tomorrow at 09:00").
- **Actions:** Snooze 5 min, Got it, Open (and tapping opens the event's sheet, also from a cold start).
- **Repeat until Got it:** every 2, 5 or 10 min, 2, 3 or 5 times. A chain stops when the event's next reminder takes over or the event ends. Swiping away doesn't stop it; Got it does.
- **Quiet hours:** reminders in the window arrive without sound or vibration (Android: a separate "Reminders during quiet hours" channel). Alarms will always ring.
- **Rolling window:** a planner in Core keeps the soonest reminders pending within the platform budget (iOS 64; Android 250; slots can be reserved for alarms in M5), over the next 14 days. If the window is full, a quiet "Keep your reminders coming" notification is the last one.
- **Rescheduled** after every sync, edit and settings change (debounced), on app start and resume, every 15 min while open, after Snooze/Got it, and from Android's background job and iOS background refresh. Only differences are sent to the OS, checked against what is actually pending (a reboot or a cleared list is repaired).
- Android: `POST_NOTIFICATIONS`, exact timing (`USE_EXACT_ALARM` / `SCHEDULE_EXACT_ALARM` ≤ API 32), heads-up channel. The plugin restores pending reminders after a reboot.

### Defaults and per-event choices
- **Default reminders per calendar** (Settings → Calendars → a calendar → Reminders). New calendars get 15 min (or the onboarding choice). Calendars added before this update start with none.
- The event sheet's chips now show what applies: "From the calendar's default reminders", or "Set for this event" with **Use calendar default**.
- All-day events only get reminders set on them, counted from 09:00.
- Hidden or cancelled events and hidden calendars get no reminders.

### Screens
- **Onboarding step** "Know where to go, on time": a sample notification, a lead-time choice and our own explainer **before** the system prompt ("Allow notifications" / "Not now").
- **Settings → Reminders** (replaces "coming soon"): permission state (allow / open system settings after a refusal), what's scheduled and when the next one fires, master switch, defaults per calendar, repeat, quiet hours with time wheels, and **Send a test reminder**.

### Web
- Notifications API through a minimal service worker (`/sw.js`), with Snooze / Got it buttons in Chrome and Edge. Reminders only arrive while OnCue is open in a tab, and the app says so. Late timers (laptop asleep) are dropped rather than shown late.

### Fixes found while building
- iOS background refresh disposed its cancellation token while the work was still running, so cancelling on expiry would have thrown.
- Web: passing the list of reminders to JavaScript spread it into separate arguments (`params object[]`), so nothing was scheduled.
- Own events got a hard-coded 15-min reminder (quick add and new events in the editor), so they never followed the calendar default. They now follow it until you pick chips on the event; the editor says so.

### Verified
- **Android emulator (API 36, Release build):**
  - onboarding explainer, then the system prompt only after **Allow notifications**; a refusal shows "Notifications are turned off", and **Open settings** opens OnCue's notification settings; turning them on there flips the card to "Reminders are on" on return;
  - an exact alarm is registered (`USE_EXACT_ALARM`, window 0) and the reminder arrived **on time with the app process killed**: "Web App. Development in 15 min", the time as body, Snooze 5 min / Got it / Open, on the high-importance `reminders` channel;
  - **Snooze** from the shade without the UI running: the notification cleared and came back 5 min later as "in 10 min";
  - **Open** after killing the app: cold start straight onto the event's sheet, notification cleared.
- **Web** (permission stubbed, because the preview browser auto-denies notifications): onboarding step, the service worker registers, Settings → Reminders states (denied, on, summary, test reminder), calendar default chips, event-sheet override and **Use calendar default**, Got it cancelling a reminder plus its repeats, Snooze rescheduling, and the snoozed reminder firing from the page timer with Snooze / Got it buttons.
- **Not verified:** real phones (timing under Doze, sounds, heads-up), quiet hours on a device, reboot restore, iOS (compiles only; no Mac), Chrome's real permission prompt and notification UI.
- **Seen, not changed:** Today's schedule header still says "1 events"; the plugin also creates its own "General" channel next to ours.

### Tests
- 269 unit tests (+39): notification text (countdown, named times, all-day, every room format incl. the HR fixture), planner (past and "now" skipped, cancelled, disabled, repeats and their limits, Got it, snooze, 64-limit with nudge, alarm reservation, snooze priority, horizon, quiet hours across midnight, all-day 09:00 anchor, DST, stable ids, which offsets apply) and the service end to end with a fake scheduler (only differences sent, repair after a lost list, window moving, no permission, Got it, dismiss, snooze surviving a restart, open, hidden/disabled, test reminder).

## Milestone 3: Events & notes (2026-11-30)

### Your own events ("My events")
- **Quick add** from the "+" button: title, Today/Tomorrow, start on the time wheel, length chips, and a live summary. Smart default: the next half hour, or 09:00 tomorrow from 21:00. **Save adds the event**, with an "Open" action on the toast. "More options" carries what you typed into the full editor.
- **Event editor** (`/events/new`, `/events/{id}/edit`):
  - title, all-day (with a date range), date, start/end on the wheel (moving the start keeps the duration; crossing midnight is shown as "(next day)");
  - room + floor (floor read from HR-style codes if left blank) + building or address;
  - colour, reminders and notes (notes on new events);
  - repeat: none, daily, weekly, or custom (every N days, weeks or months, chosen weekdays). It ends never, on a date, or after N times.
- **Edit and delete** from the event sheet. Repeating events offer "Only this one" (adds an exception) or "Delete all repeats".
- Times are stored as wall-clock time plus an IANA zone, so a weekly 09:00 stays at 09:00 across DST.
- **Export to .ics** from Settings → Calendars → My events: a download on the web, the share sheet on Android/iOS. Includes the time zone, RRULE/EXDATE and reminders as VALARMs; it imports cleanly into OnCue and other calendar apps.

### Notes on every event
- Light formatting: **bold**, bullet lists and checklists, from a toolbar. Lists continue on Enter, and Enter on an empty item ends the list.
- **Autosave** 0.6 s after typing stops, on blur, on "Done", and when the sheet closes mid-typing.
- Tap checkboxes in the read view to tick them.
- Event cards show a notes icon with checklist progress (e.g. 1/2).
- Notes on imported events live in the overlay, so they survive every refresh. Editing a repeating event keeps notes on its occurrences.

### Event sheet
- Peek/half/full snaps. Focusing a field expands it to full height.
- **Reminders** as chips (at start, 5/10/15/30 min, 1 h, 1 day before). They're stored now; notifications arrive in M4.
- **"Don't wake me for this"** for this event or the whole series (when there is one). It's stored now for the wake-up rules in M6.
- **Colour** per event, with "Use the calendar colour" to reset.
- **Hide** an event or its whole series, with Undo.
- **Room/floor correction** on any event ("Wrong room or floor?"). The floor is optional and comes from the room code when blank. The correction shows everywhere: cards, Next up, timeline and search.
- Imported events stay read-only apart from these personal settings (a hint says so).

### Search
- A new Search page (magnifier on Today and Calendar). It searches titles, rooms and addresses, course codes and names, teachers, descriptions and notes.
- Accent- and case-insensitive, and every word must match.
- Upcoming results first, then "Earlier". Results matched in notes show a snippet.

### Keyboard & back
- `--keyboard` CSS variable from `visualViewport` (web/iOS) and from Android IME insets (native listener).
- Sheets lift above the keyboard and focused fields scroll into view. The tab bar and "+" hide while typing.
- **Fixed (Android): back now closes an open sheet before going back a page.** BlazorWebView's own back callback was running first whenever there was page history.
- Finishing onboarding replaces the welcome page in history, so Back from Today no longer returns to it.

### Performance
- On phones the first iCalendar pass (loading Ical.Net and the time-zone database) took a few seconds on the first save. It now runs off the UI thread at start-up, so saving is instant.

### Fixes found while testing
- A disposed note editor broke reopening the event sheet: a cancelled debounce token was cancelled again.
- The search field and the editor's title field didn't get focus after in-app navigation (`autofocus` only works on page load).
- Pre-filling the floor made a corrected room keep the old floor.
- "1 events" is now "1 event".

### Tests
- 230 unit tests (+37):
  - manual events: DST, chosen weekdays until a date, skip one, all-day, delete, notes kept on edit, export round-trip with VALARM, RRULE text;
  - quick-add defaults;
  - notes format (parse, toggle, plain text, odd markers and markup stay text);
  - search (titles, rooms, course codes, accents, all words, note snippets, ordering);
  - room/floor overrides;
  - series hide / no-wake surviving regeneration.

### Verified
- **Web:**
  - notes (toolbar, list continuation, autosave, checkboxes, card indicator, saved on immediate close);
  - quick add (21:00+ → tomorrow 09:00), editor → weekly × 10 with room, notes kept;
  - delete one occurrence; room correction; hide + undo; "don't wake me"; search (title and note); .ics export contents.
- **Android emulator:** quick add and save (SQLite), sheet expands on focus, back closes the sheet first, first-save timing after the warm-up fix.
- **Not verified:** the full on-screen keyboard. The emulator only shows the floating toolbar because a hardware keyboard is attached; this is on the device checklist. iOS compiles only (no Mac).

## Milestone 2: Import & sync + brand kit (2026-11-30)

### Calendars
- Add calendars three ways:
  - **Hogeschool Rotterdam preset**: steps, a link to HR's manual, a paste button that checks the clipboard without reading it, link validation, and the HR room parser.
  - **Subscription link** (https/webcal, from Google, Outlook, iCloud, school or work).
  - **File import** (.ics, .vcs, .csv, with column mapping for unknown CSV headers).
- **Open with OnCue:** `webcal://` links and calendar files on Android (VIEW and share) and iOS (URL scheme, document types).
- **Calendar settings:** per-calendar colour, show/hide, refresh interval, sync status and errors, sync now, replace link, remove (with confirmation). Links are only ever shown as `host ••••`.
- **Onboarding:** welcome → add calendar (HR first) → done. The permissions step follows with reminders in M4.

### Import & sync (Core)
- **iCalendar** via Ical.Net 5:
  - time zones and DST, RRULE/EXDATE/RECURRENCE-ID, folded lines, escaped commas, CANCELLED, all-day (including HR's `TZID;VALUE=DATE`);
  - floating times, duplicate UIDs, DURATION;
  - broken events are skipped with a warning, never failing the import.
- **vCalendar 1.0 converter** and **CSV importer** (Google, Outlook, Dutch Outlook presets; day-first or month-first detection).
- **HR location parser:** building, floor and room; address; variant suffixes; multiple rooms; ONLINE; n.v.t.; ground floor. Generic fallback shows the raw text.
- **Description parser:** course code chip, course name, teachers.
- **Sync engine:** conditional GET, a content hash that ignores `DTSTAMP`/`UID`, a diff with **overlay preservation** (orphan → 30-day retention → restore, or follow an event that moved within the day), and automatic switch to composite identity for feeds that regenerate UIDs. **The HR feed does regenerate every UID on every fetch** (checked against the live feed).
- **Refresh:** on start, resume, every 15 min while open (per-source interval, default 6 h), pull-to-refresh, Android JobScheduler (hourly) and iOS BGAppRefreshTask.

### Storage
- SQLite (MAUI) and IndexedDB (web) behind one small document-store interface.
- Secrets in Keychain/Keystore, or WebCrypto-encrypted IndexedDB on the web.
- Data survives restarts (checked on web and Android).

### Web
- `POST /api/ics/fetch` proxy:
  - SSRF-safe: only public IPs, the connection is pinned to the checked address, and each redirect is re-checked;
  - 10 s timeout, 5 MB cap, 30 requests/min per IP;
  - logs the host only.

### Screens
- **Today:** a Midnight "Next up" card with live countdown, solid orange room/floor pills, address, course code and an in-progress bar. Also today's schedule with a now-line, all-day items, tomorrow's first class, and sync status.
- **Calendar:** snapping week strip (busy dots), day timeline with overlapping events side by side and a now-line, month grid with dots. Tapping a day animates into it; there's a "Today" jump.
- **Event detail sheet:** big room and floor, building and address, course, teachers, cancelled banner.
- **Pull-to-refresh**, skeletons, empty and error states.

### Brand kit (applied across the app)
- `brand.css` palette (Cue Orange, Midnight, Paper), Outfit + Inter (woff2 subsets), theme-aware `OcLogo`, the 55-icon sprite (inlined), MAUI app icon (Android/iOS variants) and splash, Android notification icon, web favicons and manifest. The kit's guide, boards and store assets are in `branding/`.
- Primary actions are orange with Midnight text; selected days use an inverse pill; the active tab is orange.
- The placeholder logo and the BrandGen tool are removed.

### Fixes found while testing
- SQLite: `PRAGMA journal_mode` must be read as a scalar (the app didn't start on Android).
- Sprite icons didn't render in the Android WebView, so the sprite is now inlined.
- A view transition timing out showed an unhandled promise error.
- The proxy's 403 was being rewritten into a misleading 400.
- Fields didn't stretch in several forms (scoped-CSS selectors).

### Tests
- 193 unit tests: ICS (incl. DST weekends, recurrence + exceptions, cancelled, broken files), location formats + garbage, CSV/vCal, URL validation and SSRF address ranges, sync diff with overlay preservation, the sync service end to end (in-memory), and day layout.

### Verified
- Web: full flows in the browser (onboarding, file import, calendar views, detail sheet, delete, proxy incl. SSRF cases).
- Android emulator: start-up, SQLite, `webcal://` intent → add → native fetch → stored → month dots.
- iOS: compiles only (no Mac).

## Milestone 1: Foundation (2026-11-30)

### Structure
- Turned the single Blazor Web App template into one shared UI across three platforms:
  `OnCue.Core` (logic), `OnCue.UI` (Razor Class Library with all UI), `OnCue.App` (MAUI Blazor Hybrid for Android and iOS),
  `OnCue.Web` + `OnCue.Web.Client` (Blazor Web App, WebAssembly), `OnCue.Core.Tests` (xUnit v3), `tools/OnCue.BrandGen`.
- Central package management, shared build properties, `global.json` for Microsoft.Testing.Platform.
- Web runs as global Interactive WebAssembly with prerendering off, plus a static boot splash.
- Removed Bootstrap and the template's sample pages.

### Design system
- Design tokens: colours (light and dark), typography scale, spacing, radii, shadows, motion durations, and spring easings
  via CSS `linear()` with fallbacks. Inter variable font bundled, with tabular figures for times.
- Theme: System / Light / Dark, applied before first paint (no flash). Native status bar and window colours follow it.
- Components: `OcButton`, `OcIconButton`, `OcIcon` (Lucide subset), `OcLogo`, `OcCard`, `OcChip`, `OcBadge`,
  `OcRoomBadge`, `OcToggle`, `OcSegmented`, `OcListGroup`/`OcListRow`, `OcTextField`, `OcSheet` (draggable bottom sheet
  with snap points), `OcTimeWheel`/`OcWheelColumn`, `OcSkeleton`, `OcEmptyState`, toasts, `OcFab`, `OcProgressRing`,
  `OcSpinner`, `OcCountdown`, `OcPageHeader` (large title that collapses into a blurred bar), `OcSectionHeader`.
- Motion: staggered entrances, View Transitions between pages where supported, springy toggles and press feedback.
  Reduced-motion respected everywhere.
- Haptics on toggles, chips, segmented control, wheel detents, sheet snaps and primary buttons (Android + iOS native).

### App shell
- Phone: bottom tab bar (Today · Calendar · Alarms · Settings) and a floating "new event" button.
  Desktop (≥ 900 px): sidebar.
- Placeholder pages with empty states; Settings has a working theme switch. Quick-add sheet preview (time wheel,
  duration chips); saving events arrives in milestone 3.
- Android: edge-to-edge with correct safe areas; back closes the open sheet before leaving the page.
- `/dev/components` gallery with every component in every state (Debug builds only).

### Branding
- Placeholder logo (one SVG) feeding the in-app logo, app icon, splash screen, favicon and PWA icons.
- All brand colours in one stylesheet; app name in one property. See `BRANDING.md`.

### Core
- `AppInfo`, `SafeUrl` (masks subscription URLs to `host ••••`), `CountdownParts` (alarm-clock-style rounding).
- Platform service interfaces so far: `IHaptics`, `IPlatformInfo`, `ISystemChrome`.
- 21 unit tests.

### Verified
- Web: built and run; checked in the browser at phone and desktop widths, in light and dark.
- Android: built, installed and run on the Pixel 7 API 36 emulator (edge-to-edge, sheet drag and back, dark mode).
- iOS: compiles on Windows. Not linked, signed or run, because that needs a Mac.
