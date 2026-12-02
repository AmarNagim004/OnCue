# Decisions

Running log of technical and product decisions for OnCue v1. Each entry says what we chose and why.
Everything here is decided and can be revisited. Entries marked **(M1)**–**(M12)** were added or changed while building that milestone.

Last updated: 2026-12-01 (Milestone 12: Dutch)

---

## 1. Platform and tooling

| Decision | Why |
|---|---|
| Stay on **.NET 10 (LTS)**, SDK 10.0.401. | .NET 11 shipped this month, but the brief says don't upgrade without asking, and .NET 10 is LTS until Nov 2028. Packages are pinned to lines that ship `net10.0` builds (for example CommunityToolkit.Maui 16.x, not 17.x, which needs net11). |
| MAUI heads: **`net10.0-android` and `net10.0-ios` only**. No Windows or Mac Catalyst heads. | The product is phone plus web. The web app is the desktop experience *and* the fast dev loop on Windows. Fewer heads means fewer platform-service implementations to maintain. |
| Minimum OS: **Android 8.0 (API 26)**, target SDK 36. **iOS 17.0**. | API 26 has notification channels and covers ~97% of active devices. iOS 17 keeps the WebKit fallbacks small (CSS `linear()` needs 17.2; older builds get a cubic-bezier fallback). AlarmKit is used on iOS 26+ behind a runtime check. |
| App ID placeholder **`com.oncue.app`**. | Must be changed before the first store upload, because it can't be changed afterwards. Lives in one place (`src/OnCue.App/OnCue.App.csproj`). |
| **Central Package Management** (`Directory.Packages.props`) plus `Directory.Build.props` (nullable, implicit usings, `LangVersion`, warnings as errors in `OnCue.Core`). | One place to see and bump every dependency version. |
| Toolchain verified on this Windows machine (smoke build of the `maui-blazor-web` template, 2026-11-30): **Android ✅, web ✅, iOS: C# compiles but no `.app` bundle is produced.** Native linking and signing need a Mac. | It tells us what "builds for iOS" can mean per milestone without a Mac (see the open question in the M0 report). |
| **(M1)** ASP.NET Core packages pinned to **10.0.15**, while this machine's runtime is 10.0.12. | 10.0.12 of `Components.WebAssembly.Server` has two published high-severity advisories (NuGet audit flags them). Packages run fine on the older runtime, but **installing the latest .NET 10 SDK** is recommended so the runtime matches. |
| **(M5)** `global.json` pins the **.NET 10 SDK** (`10.0.400`, roll forward within 10.0.x feature bands). | GitHub's macOS runners ship .NET 11 as the newest SDK, which `dotnet` would otherwise pick; the brief says don't upgrade without asking. |
| **(M1)** Tests use **Microsoft.Testing.Platform** (`global.json` → `"test": { "runner": … }`). Run with `dotnet test --project tests/OnCue.Core.Tests`. | The .NET 10 SDK no longer supports VSTest mode with xUnit v3 / MTP. |
| **(M1)** The MAUI head keeps the root namespace `OnCue` (project `OnCue.App`). | A namespace `OnCue.App` would clash with the `App` class, and `OnCue.Platform` would shadow MAUI's `Platform` helper. |
| No commits unless asked. Suggested branch per milestone (`m1-foundation`, `m2-import-sync`, …). | Keeps review per milestone easy. |

## 2. Solution structure (approved, built in M1)

The current repo holds a single stock *Blazor Web App* template project (`OnCue/`), with Interactive Server render mode and the sample Counter and Weather pages. It has no shared UI library, no MAUI head, no tests and no backend or database. It can't serve one shared UI to three platforms as it stands.

Proposed layout (the shape of the official `maui-blazor-web` template, plus Core and tests):

```
OnCue.slnx
Directory.Build.props / Directory.Packages.props
src/
  OnCue.Core/                 net10.0 class library. No MAUI/browser refs.
                              Models, ICS/vCal/CSV import, location parsers, sync diff + overlay,
                              reminder planner, notification budget allocator, wake-up rule engine,
                              platform service interfaces (ICalendarFetcher, IEventStore, ISecureStore,
                              INotificationScheduler, IAlarmScheduler, ISensorService, IHaptics, IFileImport, …)
  OnCue.UI/                   Razor Class Library. All pages, components, design tokens, CSS, JS interop, .resx.
  OnCue.App/                  .NET MAUI Blazor Hybrid (android + ios). Platform services: SQLite, SecureStorage,
                              notifications, native alarms, sensors, haptics, file/URL handlers, background refresh.
  OnCue.Web/                  Blazor Web App host (the existing project, moved + renamed). Serves the WASM app,
                              PWA manifest/service worker, and the ICS proxy endpoint.
  OnCue.Web.Client/           Blazor WebAssembly. Web platform services: IndexedDB, Notifications API, "mobile only" stubs.
native/
  OnCue.AlarmKit/             (M7) Swift AlarmKit bridge with a C interface, built into an xcframework by CI (§17).
branding/                     (M2) Brand-kit guide, boards, store icons and extras not wired into the build yet.
tests/
  OnCue.Core.Tests/           xUnit v3.
  fixtures/                   Anonymised HR-style .ics and other sample feeds.
```

Dependency direction: `Core` ← `UI` ← (`App`, `Web.Client`) ← `Web`. Platform services are registered by each head; UI only sees interfaces.

## 3. Web render mode and hosting (approved, built in M1)

- **Global `InteractiveWebAssembly`, prerendering off** for the app. `App.razor` ships a static, styled skeleton (logo + shimmer) that shows instantly while the runtime boots.
  *Why:* v1 is local-first, and on the web the data lives in the browser (IndexedDB). In Server mode every IndexedDB call would round-trip over SignalR, the app would die without a live connection, and a PWA or service-worker notifications wouldn't be possible. *Cost:* first visit downloads the .NET runtime (compressed, then cached). Prerendering would only flash an empty state, because the server can't see the user's data.
- **There is no existing backend.** The web host serves the app, the PWA assets and the ICS proxy, and nothing else. The data layer is designed so a sync backend can be added later (see §6). **(M15)** It now also hosts accounts and sync, still local-first: see §23.

## 4. Design system and UI

- **Bootstrap and the template's sample pages are removed.** Our own components live in `OnCue.UI`, prefixed `Oc` (`OcButton`, `OcSheet`, `OcToggle`, …).
- **(M1) One global component stylesheet** (`css/components.css`, classes `.oc-*`) instead of CSS isolation per component. Blazor's isolation doesn't reach into child components, which made composed pieces (an icon inside a button inside a card) awkward. Layout and pages still use isolation.
- **Tokens** in `OnCue.UI/wwwroot/css/tokens.css` (spacing, radii, shadows, typography, motion, semantic colours). Semantic colours map to **brand tokens in `brand.css`**, the only file with raw colour values.
- **Theme:** `data-theme` on `<html>` (`light`/`dark`/`system`), persisted in preferences and applied before first paint (no flash).
- **(M2) Fonts from the brand kit:** Outfit for headings and big numbers (`--font-display`), Inter for UI text with tabular figures for times. Both are served as woff2 latin/latin-ext subsets (~0.18 MB) instead of the kit's full TTFs (~1 MB).
- **(M2) Icons from the brand kit:** `OcIcon` renders the kit's 55-icon sprite. The sprite is **inlined once into the page** (`IconSprite`) and referenced as `#oc-{name}`, because external `<use href="file.svg#id">` didn't render inside the Android BlazorWebView. Seven icons the kit lacks fall back to Lucide paths.
- **Motion:** duration and easing tokens; springs via CSS `linear()` with a `cubic-bezier` fallback through `@supports`. Only `transform` and `opacity` are animated. View Transitions API where supported (Chromium/Android WebView, Safari 18+), plain transitions otherwise. Everything collapses under `prefers-reduced-motion`.
- **Navigation:** phone has a bottom tab bar (Today · Calendar · Alarms · Settings) with a floating "+" in thumb reach. At ≥ 900 px it becomes a sidebar, week view and detail side panel.
- **Bottom sheets** are custom (pointer events, snap points peek/half/full, velocity-based fling). On Android, back closes the top sheet first (back-stack service shared by MAUI and web). **(M3)** BlazorWebView registers its own back callback (WebView history) that runs before `Page.OnBackButtonPressed`, so the MAUI head also registers an `OnBackPressedCallback` *after* the web view's (callbacks run last-added-first). It asks the back stack first and otherwise passes the press on.
- **(M3) On-screen keyboard:** `--keyboard` (px of the layout viewport covered) comes from `visualViewport` on the web/iOS and from Android IME insets (the window is edge-to-edge, so the WebView isn't resized). Sheets sit above it (`bottom: var(--keyboard)`), a focused field expands its sheet to full height and is scrolled into view, and the tab bar and "+" hide while typing.
- **Haptics (M1):** in Blazor Hybrid the .NET code runs natively, so components call `IHaptics` directly (no JS round-trip). Android uses `View.PerformHapticFeedback` (segment tick, context click, confirm, reject, with fallbacks), which respects the user's system haptics setting. iOS uses the `UIFeedbackGenerator` family. No-op on the web.
- **View Transitions (M1):** the page wrapper gets `view-transition-name` only while a transition runs. A permanent name creates a stacking context that trapped bottom sheets under the tab bar.
- **Android edge-to-edge (M1):** target SDK 36 forces edge-to-edge, and Android WebView doesn't report system bars through `env(safe-area-inset-*)`. The MAUI head measures how far the status and navigation bars overlap the WebView and passes that to CSS as `--native-inset-*`. Tokens use `max(env(…), var(--native-inset-…))`, so iOS and web are unaffected.
- **Native chrome (M1):** the window background behind the WebView matches the theme, so there's no white flash. Status/navigation bar icons follow the system theme until the web UI reports the user's choice, then follow that.
- **Localisation:** `IStringLocalizer` + `Resources/Strings.resx` in the RCL. English and Dutch (`Strings.nl.resx`, **M12**, §22). No user-facing literals in markup.
- **`/dev/components` gallery:** compiled only in `DEBUG` builds. Release drops `Pages/Dev/**` from compilation, which was checked against the Release DLL. Its styles are inline in the page, so they go with it.

## 5. Branding: the OnCue brand kit (M2)

- **(M2) The brand kit is the source of truth** for colours, fonts, logo, icons and app icons. Its guide is in `branding/BRAND-GUIDE.md`, and `BRANDING.md` maps each kit file to where it lives in the solution. The M1 placeholder logo, palette and `tools/OnCue.BrandGen` are gone: the kit ships finished web icons and MAUI icon/splash sources.
- **`brand.css` is the kit file**, unchanged apart from woff2 font sources. `css/tokens.css` maps the kit's `--oc-*` tokens onto the app's semantic `--color-*` tokens, so components never reference raw brand values.
- **Applied brand rules** (from the kit's guide and boards):
  - Cue Orange is the single accent, with **Midnight text on orange**. White on orange fails contrast at 3.3:1.
  - The "Next up" card is a Midnight tile with orange room pills.
  - Selected days use an inverse (Midnight) pill.
  - The active tab icon is orange.
  - The logo is never given shadows or glows, so the onboarding glow was removed.
- **App name** stays in `<OnCueAppName>` (`Directory.Build.props`), plus the kit's `site.webmanifest`.
- **Native colours** (icon and splash tile, window background) are still read from `brand.css` by MSBuild property functions: `--oc-midnight`, `--oc-paper`, `--oc-n-950`.
- **Not wired yet:** the Android themed-icon layer and the iOS dark/tinted icons. MAUI's resizetizer doesn't generate them. The assets are in `branding/` for the Polish milestone (now milestone 9). **(M9)** Done: see §19.

## 6. Data

- **(M2) One generic document store per platform instead of five typed stores.** Each platform implements only `IKeyValueStore` (collection + id → JSON, with atomic batch writes): SQLite on MAUI (`sqlite-net-pcl`, one `docs` table) and IndexedDB on the web (`wwwroot/js/storage.js`). Typed access, caching and queries live once in Core (`CalendarStore`), with source-generated JSON (`CoreJson`, trim-safe for WebAssembly). This means less platform code and a single tested code path. A timetable is at most a few thousand occurrences, so they're kept in memory and written through.
- **Sync-ready:** every record has a stable id and `UpdatedAt` (UTC), so a backend can be added later.
- **Secrets (subscription URLs with tokens):** the source record stores only a `SecretRef` plus a masked display value (`host ••••`). The real URL goes in `ISecureStore`:
  - MAUI: `SecureStorage` (Keychain / Android Keystore). **(M2)** Android `allowBackup` is off, because restored keystore data doesn't decrypt on a new device.
  - Web: browsers have no secure enclave. The URL is encrypted with AES-GCM under a **non-extractable WebCrypto key** kept in IndexedDB. This protects against casual disk and backup reads, not against XSS.
  - **(M2)** Incoming `webcal://` links travel through an in-memory queue (`IncomingImports`), never through a page URL or query string, so the token can't end up in navigation history.
- **Time:** all scheduling code takes a `TimeProvider`, so tests are deterministic (`FakeTimeProvider`). Times are stored as UTC instants plus the source TZID. Display uses the device zone.

## 7. Import and sync

- **RFC 5545:** Ical.Net 5.2.4 (latest stable; uses NodaTime).
- **Leniency:** parse the whole calendar first. If that throws, **(M2)** split the file into UID groups (a series and its `RECURRENCE-ID` overrides stay together), re-wrap each with the file's `VTIMEZONE`s, parse each group, and skip only the broken ones. A new `BEGIN:VEVENT` always starts a new block, so an unterminated sub-component can't swallow later events. Warnings hold a UID hash and a reason, never content or URLs.
- **HR quirk** `DTSTART;TZID=…;VALUE=DATE`: **(M2)** Ical.Net 5 already parses it as an all-day date, so no pre-normalisation is needed (covered by tests).
- **vCalendar 1.0 (.vcs):** a small converter to iCalendar 2.0 (QUOTED-PRINTABLE, CHARSET, the v1 RRULE subset `D/W/MD/MP/YM/YD` with `#count` or an end date; v1 alarms dropped).
- **CSV:** own RFC 4180 parser (`,` `;` and tab), with header presets for Google, Outlook and Dutch Outlook. Day-first or month-first dates are detected from the data. Unknown headers open a column-mapping step.
- **(M2) File imports detect the HR room format** from their LOCATION values, so an HR export imported as a file still gets rooms and floors.
- **Recurrences** are expanded into stored occurrences for a window (−30 days to +400 days; files keep one extra year of history).
- **(M2) HR UID check: the HR feed regenerates every UID on every fetch.** Two fetches minutes apart shared 0 of 60 UIDs; everything except `DTSTAMP` and `UID` was byte-identical; title + start was unique for all events. The feed also sends no ETag or Last-Modified. Consequences:
  - HR sources use the **composite key** `title + start + course code`.
  - Any source switches to the composite key automatically when a re-sync shares no event ids with the previous sync but ≥ 80% of title + start pairs (`SyncDiff.ShouldSwitchToComposite`).
  - The content hash ignores `DTSTAMP` and `UID` lines, so an unchanged timetable isn't re-imported.
- **Overlay** (notes, colour, reminder overrides, hidden, wake-up exclusions, room/floor override) lives in its own collection keyed by event id and is never overwritten by sync.
  - When an event disappears its overlay is orphaned, kept 30 days, restored if the event returns, then purged.
  - **(M2)** When an event moves within the same day (so its composite key changes), the overlay follows it if exactly one new event has the same title and course code that day. If it's ambiguous, the overlay is orphaned rather than guessed.
- **HTTP:** conditional GET (`If-None-Match` / `If-Modified-Since`) where servers support it, plus the content hash. `webcal://` becomes `https://`.
- **Refresh:** on app open and resume, every 15 min while open (each source only when its interval is due; default 6 h), pull-to-refresh, and in the background:
  - **(M2) Android uses the platform `JobScheduler`** (periodic 1 h, needs network, persisted across reboots) instead of WorkManager. `Xamarin.AndroidX.Work.Runtime` pulls in AndroidX Lifecycle versions that conflict with the ones MAUI 10 pins (NU1608). WorkManager runs on JobScheduler on API 23+ anyway.
  - iOS: `BGAppRefreshTask`, best effort.
- **File handlers:** Android intent filters for `text/calendar`, `text/x-vcalendar`, `application/ics` and the `webcal`/`webcals` schemes (view and share). iOS uses `CFBundleDocumentTypes` (`com.apple.ical.ics`, `public.calendar-event`, `.vcs`) and the `webcal` URL scheme. **(M2)** Android "open with" was tested on the emulator with a `webcal://` link; iOS is compiled only.

## 8. Web ICS proxy (in `OnCue.Web`)

- `POST /api/ics/fetch` with a JSON body `{ "url": "…" }`. **POST, so the token never lands in a URL, access log or browser history.** It requires a custom header (`X-OnCue-Proxy: 1`) and sends no CORS headers, so other sites can't use it as an open proxy (the header forces a preflight that fails).
- **SSRF:** only http/https on ports 80/443. The host is resolved and *every* address is checked against loopback, private (RFC 1918), link-local, CGNAT, multicast, unspecified and IPv6 ULA/link-local ranges. The socket connects to the **validated IP** via `SocketsHttpHandler.ConnectCallback`, which closes the DNS-rebinding gap. Redirects are followed by hand (max 3) and re-validated at each hop.
- **Limits:** 10 s total timeout, 5 MB streamed cap (aborts once exceeded), rate limit per client IP (30/min). Conditional headers pass through and `ETag`/`Last-Modified` are returned.
- **Logging:** the proxy uses its own `HttpClient` (not `IHttpClientFactory`, whose default logging writes full request URIs). We log only host, status and byte count. **(M2)** Checked: the server log shows `ICS proxy calendar.google.com → 200` and no paths or tokens.
- **(M2) Verified behaviour:** a public feed returns 200. Loopback, `localhost`, the cloud metadata IP (169.254.169.254) and non-http schemes return 400 `Blocked`. A request without the custom header returns 403. Errors carry a JSON body so the status-code-pages middleware doesn't rewrite them.
- **(M2) Behind a reverse proxy** the rate limiter would see one client IP. Configure forwarded headers when deploying.
- The SSRF rules live in Core (`AddressPolicy`, `SubscriptionUrl`) and have unit tests.

## 9. Reminders

- **`Plugin.LocalNotification` 14.2.0** (it ships `net10.0-android`/`-ios` builds and supports action buttons and channels). Shiny isn't needed: its hosting model is heavier and we use no other Shiny features. **(M4)** The plugin also re-registers pending notifications after a reboot or app update (its own boot receiver), and hooks the activity's `OnCreate`/`OnNewIntent` for taps, so the head needs no extra Android code for that.
- A **notification budget allocator** in Core: iOS allows 64 pending notifications in total. Alarms (including their follow-up chains) are reserved first, then reminders in time order. The window is recomputed after every sync, app open, edit, rule change and background refresh. Android uses the same planner with a larger cap.
- Channels: `reminders` and `alarms` (high, alarm sound). Quiet hours suppress reminder sound/vibration, never alarms. **(M4)** Reminders ended up on high importance plus a separate quiet channel; see below.
- Web: Notifications API from the service worker while the site or PWA is open, with a clear note that reliable reminders need the mobile app.

**(M4) As built:**
- **Pure planner, thin service.** `ReminderPlanner` (Core) turns events + offsets + state into the exact set of notifications for a rolling **14-day** window, sorted by fire time and cut where the budget runs out (`ReminderBudget(capacity, reservedForAlarms)`). When it is cut short, the last slot becomes a quiet **"Keep your reminders coming"** nudge one minute after the last scheduled reminder. `ReminderService` runs it and sends the platform **only the differences**, compared against what the platform reports as pending plus a fingerprint (time, text, silent) of what it last sent. A lost pending list (OS cleared it, reinstall) is repaired on the next run.
- **Capacities:** iOS 64; Android 250 (no OS limit, but each pending notification is an AlarmManager entry, 500 per app, and alarms need room in M5); web 100. `ReminderService.ReservedForAlarms` is 0 until M5.
- **When it reschedules:** debounced 1.5 s after any `CalendarStore` change (sync, edits, settings), on start, on resume, on every 15-minute foreground tick, after a Snooze/Got it, and at the end of the Android JobScheduler job and the iOS `BGAppRefreshTask` (even when the sync itself failed).
- **Which reminders apply:** the event's own choice (overlay, or the definition for own events) wins, then the calendar default (`CalendarSource.DefaultReminders`). **All-day events never get calendar defaults** (a 15-min-before-midnight reminder is noise); reminders set on them count back from **09:00** on their first day. Calendars added before M4 have no default; new calendars get `ReminderPreferences.NewCalendarDefaults` (15 min, or what the onboarding step chose). Cancelled and hidden events and disabled calendars get nothing.
- **Notification text** lives in Core (`ReminderText`) with localisable templates (`ReminderStrings`, filled from `Strings.resx` by the UI). Title counts down up to 2 h ("in 15 min", "in 1 h 30 min"), then names the time ("at 14:00", "tomorrow at 09:00", "Fri at 09:00"); repeats after the start say "started 5 min ago". The body is the location exactly as the UI shows it (`UiFormat.Where` now delegates to the same code), or the time range when there is no location.
- **Repeat until Got it** is one app-wide setting (off / every 2, 5 or 10 min × 2, 3 or 5). Repeats are pre-scheduled notifications (no background process needed), and a chain stops before the event's next reminder or at the event's end. **Swiping away does not stop repeats; only Got it does.**
- **Snooze / Got it / Open** act on a reminder key (`{eventId}|{offset}`), persisted in a small `ReminderState` document so every later reschedule honours them. Snooze acknowledges the chain and adds one notification 5 minutes later; Got it and Open acknowledge it. Delivered notifications of the chain are cleared from the shade. Acknowledgements are forgotten when the event ends.
- **Notification ids:** reminders use a stable FNV hash of their identity in `[0x1000_0000, int.Max)`; ids below that range are left for alarms (M5), so a reminder reschedule never touches them. The test notification and the nudge have fixed ids.
- **Android channels:** `reminders` uses **high** importance (heads-up: a reminder that only lands in the shade is easy to miss), and quiet hours post to a separate **`reminders_quiet`** channel (low importance, no sound or vibration), because Android fixes sound per channel. The `alarms` channel is created in M5 together with its sound. Exact timing: `USE_EXACT_ALARM` (API 33+, allowed for alarm-clock apps, which OnCue is from M5) and `SCHEDULE_EXACT_ALARM` up to API 32; schedule mode `ExactAllowWhileIdle`.
- **iOS:** permission status is read from `UNUserNotificationCenter` (not-determined / denied / authorised). "Open settings" uses the notification-settings URL on iOS 16+. Reminders use the normal "active" interruption level; time-sensitive needs a paid-account entitlement and is left for alarms (M5).
- **Permission flow:** never prompted at launch. The onboarding step (sample notification, lead-time choice) asks only after **Allow notifications** is tapped; Settings → Reminders offers it again, or "Open settings" after a refusal. Nothing is scheduled without permission, but the plan is still computed so Settings can show what would arrive.
- **Web:** timers in the page (`notify.js`), notifications shown through a minimal service worker (`/sw.js`: no fetch handler, no caching) so Chrome shows **Snooze** and **Got it** buttons; the worker relays clicks to the open tab. A timer that fires more than 5 minutes late (laptop asleep) is dropped rather than shown late. Event ids are never put in a URL.

## 10. Alarms

- **Android:** written against the native APIs (not the notification plugin). `AlarmManager.setAlarmClock` → receiver → foreground service that plays audio with `USAGE_ALARM` attributes, plus a full-screen-intent notification.
  - FGS type `systemExempted` is allowed for apps holding the exact-alarm permission; `mediaPlayback` is the fallback.
  - **Cold-start budget (~2 s):** sound starts from the service, independent of the UI. The ringing activity shows a native clock-and-gradient view immediately and swaps to the Blazor mission screen once the WebView is ready. Measured on a mid-range device.
- **iOS: AlarmKit isn't bound in the .NET iOS SDK (26.5).** Checked: `Microsoft.iOS.dll` has no `AlarmKit` or `AppIntents` types. Plan: a Swift xcframework wrapper plus a .NET MAUI Native Library Interop slim binding. **This needs a Mac with Xcode 26.x.** (M7: solved with a Swift bridge built by `swiftc` on the CI Mac, §17.)
  - **Mission enforcement baseline:** when an alarm is scheduled, a chain of follow-up alarms is pre-scheduled one minute apart (default 15). The rest are cancelled when the mission is completed in the app. This doesn't depend on App Intents.
  - **Enhancement:** AlarmKit `stopIntent`/`secondaryIntent` (App Intents) to re-arm dynamically and open the mission. Whether App Intents metadata can be produced for a .NET-built app is uncertain, so this gets a time-boxed spike at the start of the iOS part of Milestone 5.
  - **iOS < 26:** a chain of time-sensitive notifications with a ≤ 30 s bundled sound, every minute, counted against the 64-notification budget. Time-sensitive delivery needs the matching entitlement, which requires a paid Apple Developer account.
- **Missions** are `IMission` plugins (Math, Shake, Steps; QR, typing and memory later). Steps falls back to Math with an explanation if the sensor is missing or permission is denied.

**(M5) As built:**
- **Core owns the rules** (`OnCue.Core/Alarms`): `Alarm` (wall-clock time in the device zone, repeat days, sound, gradual volume, vibration, snooze settings, mission), `AlarmSchedule.NextRing` (DST gap → first valid minute, overlap → first occurrence, skip date, "not before" for one-offs), `AlarmPlanner` (which rings to arm, iOS chain sizing) and `AlarmService` (store, arm after every change, ring → snooze/mission → done). Android's receiver, the UI and background refresh all go through it. 30 unit tests.
- **One-off alarms turn themselves off when they ring.** If the app wasn't running then (iOS, or an Android device that was off), the next re-arm notices the past ring and turns it off.
- **Android ringing** (`Platforms/Android/AndroidAlarms.cs`): `SetAlarmClock` per ring, with the ring details (title, sound, vibration, ramp) in the intent, so `AlarmRingService` starts the sound before any .NET UI or store exists. The service uses `MediaPlayer` with `USAGE_ALARM`, a vibration waveform with alarm attributes, a partial wake lock, and a 30-minute safety stop. Its notification goes to the silent high-importance `alarms` channel (DND bypass requested) with a full-screen intent to `MainActivity`, which then shows over the lock screen (`setShowWhenLocked`/`setTurnScreenOn`, keep-screen-on) until the ring ends.
  - **Foreground service type `systemExempted | mediaPlayback`** on Android 14+. systemExempted is allowed for exact-alarm apps. mediaPlayback is added because Android 16 logs that background audio "would be muted" otherwise (audio hardening).
  - **Measured on the API 36 emulator (Release):** cold start from a killed process with the screen off, ringing screen displayed **+1.38 s** after the alarm; the sound starts earlier, from the service.
  - The native-clock-before-WebView idea from the plan wasn't needed at that speed. Re-measure on a mid-range phone.
  - Re-armed after `BOOT_COMPLETED`, `TIME_SET`, `TIMEZONE_CHANGED` and `MY_PACKAGE_REPLACED` (`AlarmSystemReceiver`).
  - Permission problems are shown on the Alarms page with a **Fix** button: notifications, exact alarms (revocable on Android 12), full-screen intent (Android 14+), battery optimisation (the direct `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` dialog, which alarm-clock apps qualify for).
  - The first alarm save asks for notifications if the user never answered, because without them there is no ringing screen.
- **iOS (no AlarmKit yet):** AlarmKit still isn't bound and wrapping it needs a Mac (see above), so M5 ships the documented fallback for every iOS version.
  - Each ring is a chain of notifications one minute apart, each with a bundled ≤ 30 s alarm sound, sized by `AlarmPlanner` to fit **40 of the 64** notification slots (3–15 per ring). Reminders get `ReservedForAlarms` = the slots used.
  - Tapping a notification (or one arriving while the app is open) rings in the app: `AVAudioPlayer` in the Playback category (plays in silent mode), kept alive in the background by the `audio` background mode, with a vibration pulse.
  - When the app opens during a chain nobody answered, the re-arm treats it as ringing and opens the ringing screen. The chain keeps going (an `:active` ring) until the mission is done, then the rest is cancelled.
  - Time-sensitive is requested but needs a paid-account entitlement; sideloaded builds deliver as "active". The Alarms page states the limits.
- **Missions** are `MissionKind` + settings in Core, with UI components per kind (`OcMathMission`, `OcMotionMission`); adding a mission means a new kind, its generator/detector in Core and a component.
  - **Math:** easy `a + b`, medium `teen × digit + two digits`, hard `two digits × digit + three digits`. Answers are always positive; a wrong answer gives a new, different problem.
  - **Shake:** `ShakeDetector` counts peaks above **1.9 g** (gravity included) with hysteresis (re-arms below 75 % of the threshold) and a **280 ms** debounce, so one long jolt or walking doesn't count. Tuned from typical phone readings; check it on real phones.
  - **Steps:** Android `TYPE_STEP_DETECTOR` (physical-activity permission, asked when the mission is chosen in the editor, not at 07:00), iOS `CMPedometer`. Missing sensor or refused permission falls back to Math, with the reason on screen (`MissionResolver`).
  - **Volume:** while the user interacts with the mission the sound ducks to 25 % and comes back by itself after 20 s (`RingVolume`). The duck is time-limited inside the service, so a crashed UI can't leave the alarm quiet.
- **Sounds:** four original tones synthesised by `tools/gen-alarm-sounds.py` (no third-party audio): Sunrise, Classic, Pulse, Bright. 24 s, 16 kHz mono WAV, about 0.75 MB each. One copy lives in `OnCue.Web.Client/wwwroot/sounds` (web previews and test rings); the App project links them into Android `raw` and the iOS bundle root.
- **Ringing screen** (`/ringing`): immersive and always dark, whatever the theme (status-bar icons forced light while it shows). Midnight with a Cue Orange "sunrise" glow (transform/opacity only), a huge clock with a small AM/PM, Snooze (with "N snoozes left") and Stop / Start mission. Back is swallowed. Reduced motion turns off the glow and confetti.
- **Web:** alarms can be created, edited and tested; nothing is armed. **Test alarm** plays the sound in the page (`js/alarm.js`, same ramp and ducking rules).
- **(M5) iOS scene lifecycle.** The iOS 27 SDK refuses to build apps without a `UIApplicationSceneManifest`, because they would crash at launch on iOS 27; only a Mac build checks this. The app now declares one scene that uses MAUI's default configuration and a `SceneDelegate : MauiUISceneDelegate`. `webcal://`/file opening and "entered background" (which schedules the refresh task) also hook the scene callbacks (`SceneOpenUrl`, `SceneWillConnect`, `SceneDidEnterBackground`).
- **(M5) iOS launch smoke test in CI.** Without a Mac, `ios-simulator-smoke.yml` is how iOS runs at all: it launches the app in an iPhone simulator (Debug and Release) and keeps the console, crash reports and a screenshot. It caught a launch crash that compiling never could (`Platform.GetCurrentUIViewController()` throws when there is no window yet; native window lookups now go through `UIApplication.ConnectedScenes`).
- **CI for iPhone builds:** `.github/workflows/ios-sideload.yml` builds an **unsigned** Release `.ipa` on GitHub's `xcode-27` runner (Xcode 27.2, matching the .NET iOS workload) for sideloading with AltStore/Sideloadly. The App project builds only `net10.0-ios` there (`-p:OnCueIosOnly=true`; overriding `TargetFrameworks` itself would leak into Core/UI), so the runner doesn't need the Android workload. No signing secrets are involved. See `docs/ios-sideload.md`.


## 11. Testing

- **xUnit v3** in `tests/OnCue.Core.Tests`, covering everything listed in §12 of the brief. Core logic is pure and time-injected, so it can all be tested without devices.
- **Fixture:** `tests/fixtures/hr-sample.ics` is hand-written and anonymised (fake names, UIDs, tokens) and mirrors the real feed's structure, including every LOCATION format.
- **Live HR feed:** read only from the `HR_ICS_URL` environment variable, by an opt-in check that is skipped when the variable is unset. It is never written to disk, logged, committed or copied into fixtures.
- After each milestone: `dotnet test`, Android build, web build, iOS build (see open question), `CHANGELOG.md` entry and a physical-device test checklist in `docs/test-checklists/`.

## 12. Security and privacy

- No accounts, no analytics, no telemetry in v1. **(M15)** Accounts and sync now exist (§23), on the user's own server; still no analytics or telemetry.
- A `SafeUrl.Mask()` helper is the only way a source URL reaches a log or the UI.
- `.gitignore` already covers `*.env` and user files. `HR_ICS_URL` lives only in the environment.

## 13. Milestone scope notes

- Milestone 1 also does the restructure, removes Bootstrap and the sample pages, and sets up CPM, BrandGen and the gallery.
- The **time-wheel picker** and **bottom sheet** are built in Milestone 1 as gallery components (they're the riskiest UI pieces), and wired up in Milestone 3.
- **Risk spikes:** iOS AlarmKit binding and App Intents (start of the iOS part of Milestone 5); Android cold-start ringing time (start of Milestone 5).

## 14. Events and notes (M3)

- **Manual events go through the iCalendar pipeline.** A definition (`ManualEvent`: wall-clock start/end + IANA zone, room/floor/place, colour, repeat rule, reminders, skipped dates) is serialised to RFC 5545. It is then expanded by the same `IcsImporter` and diffed by the same `SyncDiff` as subscriptions. So recurrence, DST, exceptions, overlays and orphan handling are all the tested code paths, and export is the same serialiser. Occurrences are regenerated after every change and on app start (the window moves forward). Identity is the definition id (+ recurrence date), so notes stay on an occurrence when its title or time changes, and on the first occurrence when a single event becomes a series.
- **Repeat options** are a deliberate subset of RRULE: daily, weekly (optionally on chosen weekdays), monthly, with an interval, ending never, on a date (`UNTIL` as a floating end of day) or after a count. "Delete only this one" adds an `EXDATE`. Editing applies to the whole series. Per-occurrence edits (`RECURRENCE-ID` overrides) are out of scope until someone needs them.
- **Notes format: a small markdown subset stored as plain text:** `**bold**`, `- ` bullets, `- [ ] ` / `- [x] ` checkboxes. Rendering is done by `NoteDocument` in Core into typed blocks and spans, and Razor renders those as text nodes, never as markup. So there's no HTML to sanitise, notes stay readable in exports and search, and checkbox toggling is a line edit. A `contenteditable` rich-text editor was rejected: inconsistent across WebViews and hard to keep safe. The editor is a textarea with a formatting bar and list continuation on Enter.
- **Autosave:** debounced 600 ms, plus flush on blur, "Done", switching events, and disposal (closing the sheet mid-typing).
- **Personal settings on events:** imported events are read-only except for the overlay. That covers notes, colour, hidden, reminders, "don't wake me", and the room/floor override. For manual events, colour and reminders are saved on the definition so they apply to all repeats.
- **Series settings** live in their own `SeriesOverlay` collection keyed by source + series key ("hide the whole series", "don't wake me for this series"). Turning a setting on for one scope clears the other, so the toggle always reflects one place. For HR (composite identity) the series key is title + course code, and for UID feeds it's the UID.
- **Room/floor override:** stored only when it differs from the feed, so a later fix in the feed isn't masked. A room override is parsed with the HR room parser (so `H.5.314` implies floor 5); a floor override alone corrects the floor of a single-room event. `EventPresentation.Location` applies it everywhere (cards, Next up, timeline, sheet, search).
- **Search** is in-memory over all stored occurrences of enabled calendars (a timetable is a few thousand at most). It's accent- and case-insensitive (Unicode decomposition), every term must match, upcoming results come first, then past ones.
- **Export:** `IFileExport` per platform: a Blob download on the web, `Share.RequestAsync` with a cache file on MAUI. Reminders are exported as `VALARM DISPLAY` triggers.
- **Warm-up on phones:** the first Ical.Net/NodaTime pass loads the time-zone database (several seconds on Android). The MAUI head runs one throwaway expansion plus the regeneration on a background thread at start-up. On the web (single-threaded WASM) it runs inline, where it is fast.

## 15. Wake-up rules (M6)

- **Generated alarms are ordinary `Alarm` records** with a `WakeUp` link (rule, day of the first event, position in the series, event id/title/start) and a fixed **`Date`** (a dated alarm rings once, on that date, never "the next occurrence"). So ringing, missions, snooze, the Android service, iOS chains and the editor all work unchanged.
- **Idempotent by construction:** a slot's alarm id is a stable hash of rule + day + position (`WakeUpPlanner.SlotId`), so regenerating updates the same alarms in place and never duplicates. `WakeUpPlanner` is pure (rules + events + stored alarms → upserts, deletes, notices) and unit-tested; `WakeUpService` runs it.
- **When it regenerates:** right away after a rule or guard-rail change; debounced (1.5 s) after any calendar change (sync, edits, overlays such as "Don't wake me for this"); on start, resume and the 15-minute tick (the 7-day window rolls forward); in the Android sync job and the iOS background refresh; after a time-zone change on Android (wall-clock times move, the events don't). The window is **today plus 7 days**.
- **What counts as the first event:** timed (not all-day), not cancelled, not hidden, in an enabled calendar the rule includes (default: every calendar, also ones added later), not excluded with "Don't wake me for this" (event or series), title not containing a keyword (case- and accent-insensitive), and not a placeholder. **"n.v.t." placeholders:** HR's parser turns `n.v.t.` into "no location", so an HR event without a location doesn't count; other calendars only skip a literal "n.v.t." location (a manual "Dentist" without a place still counts). "Online" uses the effective location (room override applied).
- **Times:** first alarm = start − lead (online events may have their own lead), then every gap minutes; alarms at or after the start are dropped. **Earliest time** (default 05:30, can be turned off): if the first alarm would be earlier, the whole series moves later, keeping its spacing; if that pushes everything past the start, the day has no alarms ("starts before your earliest alarm time"). The rule's days are the days of the **event** (a 00:30 event can ring the evening before).
- **Guard rails are global, not per rule:** earliest time, ignore keywords, skipped days ("Skip tomorrow" = skip a date, also per day on the Alarms page and in Wake-up rules), vacation mode with an optional last day. Lead time, count, gap, online lead, calendars, mission, sound and snooze are per rule.
- **Two rules never ring at the same minute** (the first rule in the list wins that minute).
- **A morning is frozen once it has started:** after one alarm of a rule's day has rung (or is ringing/snoozed), regeneration leaves that day alone, so a late sync can't delete or move a ringing series. Past days are cleaned up the next day.
- **Manual edits are overrides per field.** Saving a generated alarm records which settings differ from before (`WakeUpEdits`: on/off, time, label, sound, vibration, gradual volume, snooze, mission). Regeneration rebuilds the alarm from the rule and re-applies only those fields. **A moved time is kept as a shift** (e.g. 10 min earlier), so if the event moves the alarm moves with it and stays 10 minutes earlier. "Reset to the rule" clears the overrides. Generated alarms can't be deleted (they'd come back); they're turned off instead, or the day is skipped.
- **Mission only on the last alarm** (default on): earlier alarms stop with one tap. **Finishing a mission on a wake-up alarm turns off the rest of that morning's series** ("you're up"); stopping an alarm without a mission doesn't. Snooze is off by default for rules (the next alarm is the snooze).
- **Notices:** only after a sync that changed events (`CalendarSyncService.Synced`), not after the user's own changes. When the first event of **today or tomorrow** moved to another start time, or disappeared, one quiet notification per day: "Tomorrow now starts at 11:00 · Software construction · alarms moved to 10:00 – 10:10", or "No wake-up alarm tomorrow". Not for a skipped or vacation day, and not once the morning has started. Fixed ids just below the reminder range (a reminder reschedule never cancels them), `ReminderKind.Notice` (no actions, quiet channel); tapping opens the event.
- **iOS budget:** with a week of series there are far more rings than the 40 alarm slots. The planner now (1) ends each ring's chain where the next ring starts (a series takes over from itself) and (2) arms rings in time order until the budget is full. Later rings are armed on the next app open, resume or background refresh. When the app opens mid-series, the **latest** unanswered ring is the one shown (it may carry the mission).
- **Web:** rules and generated alarms work (to set up and preview); nothing rings and no notices are sent.
- **(M6) UI fix:** page-scoped `::deep` rules only work under an element the page itself renders. The Alarms, alarm editor and wake-up pages now have a root `<div>`; this also fixes M5's alarm-editor time card, which was never centred.

## 16. Roadmap after M6 (decided 2026-12-01)

The user asked for these before Polish, so the milestones are now: **7 AlarmKit**, **8 work schedule calendar**, **9 Polish** (spec §11).

- **M7, AlarmKit:** iPhone alarms should behave like the Clock app (ring through silent mode and Focus, system alarm UI on the lock screen). AlarmKit isn't in the .NET iOS SDK, so it needs a small Swift wrapper (xcframework) and a Native Library Interop binding. Building the Swift part needs Xcode. There's no Mac here, but GitHub's `xcode-27` runner already builds the `.ipa`, so the wrapper can be built in CI too. Testing still needs a real iPhone on iOS 26+, plus a paid developer account if the AlarmKit entitlement requires one (to check first). The mission has to be enforced through AlarmKit's stop/secondary intents (App Intents); whether a .NET app can ship App Intents metadata is the first spike. The notification chain stays for iOS < 26. **As built: §17** (no binding project and no App Intents were needed).
- **M8, work schedule calendar:** a new manual calendar type in Settings → Calendars. Pick the days and a start/end time per day (name, optional place), plus a per-day switch for "may trigger wake-up alarms". It is built on the existing manual-event pipeline (DECISIONS §14): a weekly repeat with per-day times. The per-day switch maps onto "Don't wake me for this" at series level, or onto a calendar-level day mask that wake-up rules read. **As built: §18** (the series-level switch).

## 17. AlarmKit: real iPhone alarms (M7)

- **A Swift bridge with a C interface, built by `swiftc` in CI.** AlarmKit is Swift-only (generics, async), so it can't be bound for .NET. `src/OnCue.AlarmKit/OnCueAlarmKit.swift` exposes five `@_cdecl` functions (state, request, sync, stop-alerting, observe) that take C strings (JSON) and C callbacks. `build.sh` compiles it into a dynamic `OnCueAlarmKit.xcframework` (device arm64 + simulator arm64/x86_64) with plain `swiftc`, so there is no Xcode project to maintain. Both iOS workflows run it before `dotnet build`. The C# side (`Platforms/iOS/IosAlarmKit.cs`) is `DllImport("__Internal")` plus `[UnmanagedCallersOnly]` callbacks.
  - **Rejected: a Native Library Interop binding project.** It needs an Xcode project and a Mac at build time, and generates Objective-C glue for an API we only call five ways.
  - `OnCue.App.csproj` links the framework **only when it has been built** and then defines `ONCUE_ALARMKIT`. The Windows compile check also defines it (nothing is linked there), so the interop code is always compiled. A Mac build without the framework gets a stub and keeps notification chains.
  - **AlarmKit is weak-linked** (`-weak_framework AlarmKit`) and every call is behind `#available(iOS 26.0, *)`, so the app still starts on iOS 17–25. `build.sh` prints the load commands to show this.
- **Which way an iPhone rings is decided at run time** (`IAlarmScheduler.Style`, replacing `UsesNotificationChains`): AlarmKit allowed → `SystemAlarms`; iOS < 26, AlarmKit refused, or not asked yet → `NotificationChain` (the M5 behaviour). Android is `Single`. Switching cleans up the other kind: chains are cancelled when AlarmKit takes over, and system alarms are cancelled when it's refused.
- **Permission:** asked when the first alarm or wake-up rule is saved (`AlarmAccess.AskOnceAsync`), like notifications were. On iOS 26+ only AlarmKit is asked, because alarms don't need notifications there. Not asked yet or refused shows as a problem on the Alarms page ("Let your alarms ring like real alarms"). **Fix** asks, or opens OnCue's page in Settings after a refusal. Once allowed, the alarms move from notifications to system alarms straight away. `NSAlarmKitUsageDescription` is in Info.plist. AlarmKit needs **no entitlement**, so a free-account sideload should work; this is the first thing to confirm on the phone.
- **No App Intents in M7: the mission is enforced with follow-up alarms**, the baseline planned in §10.
  - A ring with a mission gets **10 follow-up system alarms, 2 minutes apart** (`AlarmPlanner.FollowUps`, `FollowUpEvery`). Each has the title "… · finish your mission in OnCue". Tapping Stop on the lock screen only buys 2 minutes; finishing the mission in the app cancels the rest.
  - The follow-ups stop where the next ring begins, so a wake-up series takes over from itself, like chains do.
  - At most **48 system alarms** are armed at once, nearest first. AlarmKit documents no limit; this is a safety margin, and later rings are armed on the next open, resume or background refresh.
  - Why not intents: a `stopIntent`/`secondaryIntent` would need App Intents metadata in the app bundle. Xcode generates that for an app target it builds, which we don't have. Follow-ups give the same guarantee without it. An "Open mission" button through an intent stays a possible later improvement.
- **Snooze:** an alarm **without** a mission gets the system **Snooze** button (AlarmKit countdown, the alarm's snooze length). It can't count snoozes, so "at most N" isn't enforced there. An alarm **with** a mission has no system snooze, because it would collide with its follow-ups; the app's ringing screen snoozes instead, with the limit. If a countdown can't be scheduled, the bridge retries without the Snooze button.
- **When the app is open,** it takes over. When a system alarm of ours starts ringing while OnCue is in front, the app opens its own ringing screen (mission, ducking, snooze limit) and silences the system alert. When the ringing screen starts its own sound for any reason, and when it stops, any ringing system alarm is stopped. A re-arm never cancels a system alarm that is ringing or snoozed: only the app's explicit stop does.
- **Opening the app later:** a mission alarm that rang counts as ringing until its follow-ups have run out, so the app opens straight to the mission (`AlarmPlanner.RingWindow`). A system alarm without a mission was answered on the lock screen, so nothing is shown. A one-off alarm that rang is turned off, now also when it is the one still ringing. Before, a one-off picked up by "opening mid-chain" would have re-armed for the next day after its mission.
- **Ids:** each system alarm's UUID is a hash of the alarm, time, title, sound and snooze (`AlarmPlanner.SystemAlarmId`), so a re-arm leaves unchanged alarms alone and only cancels or adds what changed.
- **Tint:** Cue Orange, read at build time from `brand.css` like the window colours (`BrandAccent` → `BrandColors.AccentHex`) and passed to Swift. There's still one source for colours.
- **Not done here (needs the phone):**
  - how the alert looks on the lock screen and in the Dynamic Island;
  - whether the bundled 24 s WAV loops for as long as the alarm rings;
  - how a countdown (snooze) shows without a Live Activity widget extension (none is shipped; AlarmKit wants one for countdown UI);
  - and whether follow-ups stack when an alarm is left ringing.
- **(M8) First compile:** the bridge compiled in CI on the first push (iOS sideload build of 5cca226).

## 18. Work schedule calendar (M8)

- **Each work schedule is its own calendar** (`SourceKind.WorkSchedule`), not part of "My events". It has its own name, colour, on/off switch, default reminders and delete, and someone with two jobs adds two. The definition (`WorkSchedule`: shifts per weekday, optional place, IANA zone, start date, days off) is stored in a `schedules` collection under the calendar's id and is deleted with it. The calendar name is the shifts' title, so renaming the calendar regenerates them.
- **Built on the manual-event pipeline (§14):** each working day becomes one weekly `ManualEvent` (`BYDAY` that day) and goes through the same iCalendar serialiser, importer and `SyncDiff`. Recurrence, DST (wall-clock times), overlays, orphan handling and `.ics` export are the existing tested paths. Occurrences have no `ManualId`, so they never open the event editor. A shift's edit button opens the schedule instead.
- **Stable identity:** a day's series id is a hash of schedule id + weekday (`WorkSchedule.SeriesId`). Changing a day's hours keeps the series. The occurrence key includes the start time (UID strategy), so a note moves with the overlay re-match (title + date) that subscriptions already use.
- **Night shifts:** an end time at or before the start time ends the next day. Equal times are refused in the editor (the model would read them as 24 h).
- **"May wake me" per day is the day's series overlay** (`SeriesOverlay.ExcludeFromWakeUp`), the same switch as "Don't wake me for this series" on a shift's sheet. So there's one place for the setting, both screens always agree, and wake-up rules needed no change. Like "Don't wake me for this", a skipped shift lets the rule fall through to the next event that day. Saving the schedule clears the overlay for days that are no longer working days.
  - Rejected: a day mask on the calendar that wake-up rules read. It would be a second switch next to the series setting, and the two could disagree.
- **No made-up history:** shifts start on the day the schedule was made (`StartsOn`). Editing keeps that date and applies to every week, past ones included, like editing a repeating event (§14). Keeping past weeks as they were would need dated versions of the schedule. That isn't worth it for a timetable you only look ahead in.
- **Day off** = an `EXDATE` on that day's series (a date in `DaysOff`), from the shift's sheet with Undo. Upcoming days off are listed in the editor, where they can be undone. Days off are never pruned, so a past day off stays off in the history.
- **Defaults:** a new schedule starts as Mon–Fri 09:00–17:00 with every day allowed to wake you. A day you add takes the hours you set last, and "Use these hours for every working day" copies one day's hours to the others. Minutes are in 5-minute steps (the shared time wheel).
- **Not in M8:** alternating weeks, rotating rosters, per-week exceptions other than a day off, or a different hour on one date. A roster that changes week to week is better served by its own feed (subscription) or by events in "My events".

## 19. Polish (M9)

- **Desktop layout is decided in .NET, not only in CSS.** `ShellService.IsWide` follows `matchMedia("(min-width: 900px)")`, because the week view and the side panel render different components, not just different styles. Rendering both and hiding one with CSS would double the work on phones. The flag updates live when the window is resized.
- **Week view only on the desktop.** A phone gets the swipeable week strip and one day. Seven columns at 375 px would be about 45 px each, too narrow to read. The week grid (`OcWeekTimeline`) reuses `DayLayout` per day, so overlapping events sit side by side within a day, and an event past midnight shows in both days.
- **Event details in a side panel, not a new page.** On the desktop the event sheet (`OcSheet Side`) docks on the right with no scrim and isn't modal, so the week stays clickable and another event swaps in. At ≥ 1200 px the page makes room (`html.has-side-panel`). Between 900 and 1200 px it overlays, because squeezing the week to about 250 px would be worse. Phones keep the draggable bottom sheet. Other sheets (New event, pickers) stay modal everywhere.
- **Keyboard shortcuts:** `t`, `n`, `/`, `?`, `←`/`→` (the brief asked for t, n and the arrows). One document listener in oncue.js passes keys to `ShellService`. Pages register handlers and the newest is asked first, so the Calendar takes `t` and the arrows while it's open, and the shell's fallback handles the rest (`t` goes to Today). Keys are ignored while typing, with Ctrl/Alt/Cmd, inside controls that use arrows themselves (segmented, week strip, wheels), and while a modal sheet is open. The side panel doesn't block them.
- **Today in two columns** uses a container query on a wrapper (`.today-layout`), not a media query, so it falls back to one column when the side panel narrows the page. Only that wrapper is a container: `container-type` adds layout containment, which would make fixed-position sheets inside it position against the wrapper instead of the window.
- **Page errors:** an `ErrorBoundary` around `@Body` in `AppShell` shows a card with Try again and Go to Today, and resets on every navigation. Blazor's red error bar is still there for errors outside a page (the shell itself).
- **Contrast (WCAG AA):** the token pairs the components use were checked in both themes. Two fixes:
  - Dark-mode orange text (`--color-primary-text`, `--color-accent-text`) is Cue mixed 85 % with Paper: 4.9:1 on sheets (`surface-raised`), where plain Cue was 4.3:1. `brand.css` is unchanged. The mix lives in `tokens.css`, as the kit's raw values stay in `brand.css`.
  - The error bar uses Midnight text on red (4.6:1), as primary buttons use Midnight on orange.
  - Disabled text stays below 4.5:1: WCAG exempts disabled controls.
- **Focus:** a modal sheet traps Tab and Shift+Tab and returns focus to what opened it on close. The side panel returns focus too, but doesn't trap, because it isn't modal.
- **Event index:** `CalendarStore` keeps events sorted by start (rebuilt lazily after any change). A range query takes events starting before `to` and no earlier than `from` minus the longest event, with 2 days of slack for floating all-day dates. A test checks it against a full scan. This keeps Today, the calendar and the 7-day wake-up planning cheap with a few thousand occurrences.
- **Search pages its results** (50 at a time, "Show 50 more") instead of `<Virtualize>`. Results are grouped under day headers and have different heights, which virtualization handles badly. A button keeps it simple and screen-reader friendly.
- **iOS icons:** a hand-made asset catalog (`Platforms/iOS/Resources/Assets.xcassets/appicon.appiconset`) with the kit's 1024 px light, dark and tinted icons ("single size", iOS 18 appearances). actool makes the other sizes. It replaces `MauiIcon` on iOS, because resizetizer can't make appearance variants. `XSAppIconAssets` already pointed at `appicon.appiconset`. This only builds on a Mac (CI). **(Fixed in M15)** Left to MAUI's default globs, the catalog was skipped on the Mac ("would result in a file outside of the app bundle": the SDK placed those NuGet-defined items relative to the package folder), so every `.ipa` from M9 on had no icon. The project now removes the glob items and declares the catalog itself (`ImageAsset`, `Link="Assets.xcassets\…"`), and the files are no longer also copied in loose.
- **Android themed icon:** already done: the resizetizer in this MAUI version writes an adaptive icon with a `<monochrome>` layer from the foreground, the same silhouette as the kit's `ic_launcher_monochrome`. The kit PNGs stay in `branding/` unused.
- **Not in M9:**
  - a desktop month view with event titles (it still shows dots);
  - drag to create or move events;
  - a Dutch translation (strings are ready);
  - measuring start-up on a real mid-range Android phone (on the checklist).

## 20. Phone feedback (M10)

Changes after the user tested the M8 build on an iPhone. M10 isn't in the spec (§11 ends at M9); it's this round of feedback.

- **Sheet drag vs inner scrolling:** a pointer that goes down inside a wheel (`.oc-wheel`), a swipe row, or any element below the sheet body that can scroll vertically never starts a sheet drag. On iOS the first `pointermove` can arrive before the native scroll claims the touch, so the sheet and the wheel used to move together. The sheet's grabber, header and non-scrolling parts still drag it.
- **New alarms don't repeat.** A one-off is the safer default: an alarm that silently repeats on weekdays rang when it wasn't wanted. Repeat is one tap on the day picker.
- **Swipe to delete (`OcSwipeRow`):** one row component with the gesture in oncue.js (`initSwipe`). Short swipe: the action stays revealed (88 px). Past half the width, or a fast fling: it runs immediately. There's no confirmation; Undo in the toast instead (it's quicker and matches iOS/Android lists). Horizontal intent is decided after 8 px, so vertical scrolling is untouched (`touch-action: pan-y`). A drag never counts as a tap on the row.
  - **What an event swipe does:** your own events are deleted (only that occurrence of a repeating one, an `EXDATE`; Undo saves the previous definition back). Subscribed calendars and work schedules can't be changed from the app, so the same swipe **hides** the occurrence (the existing per-event overlay). The button says which.
  - **Where:** Today's list and all-day cards on Today and the Calendar. Not on the day/week timelines: blocks there are narrow, overlap and sit next to the day swipe. Not in search, which also lists hidden events, so a hidden one wouldn't disappear.
  - Swiping is a shortcut only: the same actions are on the details sheet and in the alarm editor (keyboard and screen readers).
- **+ menu:** on a device that can ring alarms (`IPlatformInfo.CanRingAlarms`), + on Today and Calendar opens a speed dial: Quick alarm, Alarm, Event (Event nearest the thumb, as the most used). On the web it stays a single "New event" button. Android back and Escape close the menu. The desktop sidebar keeps its New event button; alarms are phone-only.
- **Quick alarms are normal one-off alarms with `Quick = true`:** `Time` keeps seconds, so "in 10 min" rings 10 min from now, not at the next whole minute. `NotBefore` (§10) makes a time past midnight ring tomorrow. Default sound, no mission, default snooze. Quick alarms are removed by `AlarmService` once they're off and neither ringing nor snoozed: after the ring is dealt with, or when the user turns one off (the toast offers Undo). Rejected: a separate timer type with its own scheduling path. That would be a second way to ring, with its own Android/iOS/AlarmKit code to keep in step.
- **Volume while ringing:**
  - **Android:** the alarm stream goes to its maximum when the ring service starts. A 500 ms tick puts it back if it was lowered, and it's restored on stop. Volume keys are swallowed in `MainActivity.DispatchKeyEvent` while `AlarmRingService` rings, so they neither lower the volume nor leave the ringing screen. Gradual volume still works: the player ramps within the stream.
  - **iPhone, in the app:** OnCue's ringing screen holds the system volume at 100 % with an off-screen `MPVolumeView` (its slider is the only way to set the system volume; Alarmy and others use it, and while it's in the window iOS shows no volume pop-up). A KVO observer on `outputVolume` raises it again when the buttons lower it. The previous volume is restored afterwards.
  - **iPhone, system alarms (AlarmKit) can't do either.** AlarmKit plays at the ringer volume and has no volume API. Apple's AlarmKit FAQ says any hardware button that AlarmKit reacts to stops the alerting alarm. There's no setting to change that. Missions still re-ring with follow-ups (§17). A possible follow-up: give *every* AlarmKit alarm follow-ups until it's stopped in OnCue (as missions already do). That would cover an accidental volume press, but the system Stop button would no longer be enough. Not done without asking the user. **M11:** while OnCue runs in the background it now rings alarms itself instead of AlarmKit, which avoids both limits (§21).
- **Ringing screen look:** a bell with three ripples, faint stars that fade into the sunrise glow, and the name in a frosted pill. Only transform and opacity animate. Everything stops with reduced motion. The AlarmKit alert can only be styled through its title, button text, text colours, SF Symbols and tint. Snooze sits on the tint, so it gets Midnight text (`BrandColors.InkHex`, from `--oc-midnight`).


## 21. Ringing like Alarmy (M11)

The user's M10 follow-up: on an iPhone, Alarmy keeps an alarm at full volume, raises it again when it is turned down, the volume buttons don't stop it, and the alarm "stays on top of everything". OnCue should work the same way.

- **How Alarmy (and the open-source Flutter `alarm` package) do it on iOS:** the app keeps running in the background with a silent, looping, mixable audio player (the `audio` background mode, which OnCue already had for the ringing screen). A running app can ring the alarm itself at the right time with its own player: through silent mode, at a volume it controls, and the volume buttons only change the volume (they stop only AlarmKit alarms). The volume is set with an off-screen `MPVolumeView` slider and checked again every second. A force-quit app can't run, so Alarmy asks users not to swipe it away and warns when it was closed. Sources: the `alarm` package's README and Swift sources (`BackgroundAudioManager`, `AlarmRingManager`, `AppTerminateManager`).
- **OnCue's version (`IosAlarms.Background.cs`):**
  - **Keep-alive:** when OnCue goes to the background with an alarm set, it plays one second of silence on a loop (`Playback` + `MixWithOthers`, so music and calls are unaffected and other apps never interrupt it). It stops in the foreground, while ringing, and when no alarm is set. After an interruption (a call, Siri) it starts again.
  - **Takeover:** a timer (re-checked against the clock at least every minute) fires 5 s before the next ring. OnCue then *claims* the ring: the AlarmKit alarm or notification for that one time is cancelled. At the ring time it starts its own sound (100 % volume held: KVO plus a once-a-second check) and calls `AlarmService.OnRingAsync`, exactly like a ring from the system. A notification "Tap to stop" (silent, time-sensitive) is posted at once and again every 30 s while OnCue isn't in front: on the lock screen, and as a banner over other apps. Tapping it, or opening OnCue, shows the ringing screen.
  - **Backup:** while OnCue rings, the ring's system follow-up (AlarmKit) or chain notification is kept 1–2 minutes ahead by a re-arm every minute. If OnCue is swiped away mid-ring, the system alarm rings within two minutes. If OnCue isn't running at ring time (swiped away earlier, phone restarted, killed for memory), nothing was claimed and AlarmKit or notifications ring as in M5/M7: the layered design means the keep-alive can only add, never lose, an alarm.
  - **Swiped away:** iOS tells a running app it is being terminated. With alarms set, OnCue posts "OnCue was closed: your alarms still ring, but not at full volume. Open OnCue once and leave it in the background." The Alarms page note says the same up front.
- **Volume buttons:** while OnCue's own player rings, a volume press changes the volume for a moment (iOS shows its volume HUD on the lock screen) and OnCue puts it back to 100 %; it can't stop the alarm. This is only possible because the sound is OnCue's, not AlarmKit's.
- **"Stays on top":** iOS doesn't let any app draw over other apps or the lock screen. Alarmy can't either: its alarm keeps sounding until you stop it in the app, and notifications bring you back. OnCue does the same (sound, lock-screen notification, repeated banners).
- **Android, really on top:** when the ringing screen is left (home, recents, another app) while an alarm rings, the ring service brings it back every 1.5 s. Android only lets a background app start its screen with "Display over other apps" (`SYSTEM_ALERT_WINDOW`, which Alarmy also asks for). It's a new `AlarmPermission.AppearOnTop` on the Alarms page's checklist. A permission dialog over OnCue (Steps mission) doesn't count as leaving: visibility is tracked with `OnStart`/`OnStop`, not focus.
- **Costs and risks, accepted:**
  - **Battery:** a silent audio loop keeps the app and the audio hardware awake while an alarm is set. Alarmy accepts the same trade. A setting to turn it off is possible later.
  - **App Store review:** Apple may question the audio background mode for silence (Guideline 2.5.4). OnCue is sideloaded for now. For a store release, explain that the alarm is the audio feature, as alarm apps do, or keep AlarmKit only behind a setting.
  - **Unverified on a device:** whether the `MPVolumeView` slider changes the volume while the phone is locked. The Flutter package and Alarmy rely on it. If it doesn't, the alarm still rings at whatever volume is set, through silent mode.
- Rejected: a Notification Service Extension or critical alerts (critical alerts need an Apple entitlement given to health/safety apps only, and still can't loop a sound); a Live Activity (it can't make sound or hold the volume).

## 22. Dutch (M12)

The user asked for Dutch, with the device language deciding the default.

- **One culture for the whole process.** `AppLanguage` (UI) sets `CultureInfo.DefaultThreadCurrentCulture` and `…UICulture`. That covers strings (`L["Key"]` and native `Strings.Get`), dates, times and the first day of the week. Only the defaults are set at start-up, because `CultureInfo.CurrentCulture` lives in the async flow: setting it at start-up would pin the old culture on the main thread after a later change.
- **The choice:** Settings → Appearance → Language: Automatic / English / Nederlands. `LanguageChoice` (Core, unit-tested) turns it into a culture:
  - **Automatic** is the device language when OnCue has it (en, nl), else English.
  - **The region stays the device's** where that culture exists. English on a Dutch phone is `en-NL`: English text with Dutch dates and a 24-hour clock. German phone: `en-DE`. Dutch where `nl-<region>` doesn't exist: `nl-NL`.
  - Language names in the picker are in their own language ("English", "Nederlands").
- **Where the choice is kept (`ILanguageStore`):** MAUI `Preferences` (read in `MauiProgram` before anything builds, because channel names, notification categories and Core texts read strings while the app is built, also when Android starts the process for an alarm). Web: `localStorage` `oncue.lang` (boot.js `window.ocLang`), read in `Program.cs` before `RunAsync` so the right satellite assembly loads. Not in the document store: that isn't available that early.
- **The device language:**
  - Android: the app's resource configuration, which reflects Android 13+'s per-app language (`locales_config.xml`, `android:localeConfig`).
  - iOS: `NSBundle.PreferredLocalizations` with the device region. `CFBundleLocalizations` (en, nl) tells iOS the app has Dutch, since the strings are .NET resources rather than `.lproj` files. This also adds the per-app Language setting in iOS Settings.
  - Web: `navigator.languages[0]`. The web head loads all ICU data (`BlazorWebAssemblyLoadAllGlobalizationData`), because the language may differ from the browser's.
- **Changing it while the app runs (`LanguageService`):**
  - The culture switches, and the Core singletons get new texts (`LocalizedTexts.ApplyTo`: reminder, alarm and wake-up texts).
  - Android notification channels are renamed (allowed for the same id).
  - Reminders are rescheduled and alarms re-armed, because their texts are baked into scheduled notifications and system alarms.
  - The UI reloads (`forceLoad`). On the web the reload restarts the app with the saved choice.
- **Known limit:** the notification buttons (Snooze / Got it / Open) are registered once per app start by Plugin.LocalNotification. They switch language at the next start.
- **Permission prompts (iOS):** `nl.lproj/InfoPlist.strings` translates `NSAlarmKitUsageDescription` and `NSMotionUsageDescription`. `en.lproj` keeps English a real localization.
- **Translation:** every one of the 667 strings, in informal Dutch (je/jouw), with one glossary: wekker, afspraak, agenda, herinnering, missie, wekregel, werkrooster, lokaal, verdieping, sluimeren, "Begrepen". A test checks that every English key has a Dutch value with the same placeholders. New strings go into both files (the scratchpad tool `addstrings2.py` takes `key → [English, Dutch]`).

## 23. Accounts and sync (M15)

The user asked for sign-in so the iPhone that's already in use, with its imports, and the web show exactly the same data, **without losing anything** on the first sign-in. Hosting and sign-in were asked (CLAUDE.md): **a VPS with Docker** and **email + password plus "Continue with Google"**.

- **One server.** `OnCue.Web` keeps serving the web app and the ICS proxy, and now also hosts accounts (`/api/auth/*`) and sync (`/api/sync/*`). It ships as one container (`Dockerfile`) behind Caddy for HTTPS (`deploy/`); see `docs/deploy.md`. Data: SQLite (`/data/oncue.db`, EF Core migrations applied at start-up) plus the Data Protection key ring (`/data/keys`), both on one volume. *Why:* a personal app on one small VPS; SQLite needs no second container. Writes are serialised in-process, so this is **single-instance by design**.
- **Sign-in: ASP.NET Core Identity** (`AddIdentityApiEndpoints`, with our own small endpoints so we control the errors, the allowlist and Google).
  - **Native apps get bearer + refresh tokens** (Identity's bearer scheme; 1 h access, **180-day refresh**, renewed on use, so a phone that's offline for months stays signed in). Tokens live in the Keychain / Keystore (`ISecureStore`, key `account-tokens`).
  - **The web uses an HttpOnly cookie** (`oncue.auth`, SameSite=Lax, 180 days sliding): it's served by the same server, so no token is ever readable by script. Every API call needs the header `X-OnCue-Api: 1`; browsers can't send a custom header cross-site without a CORS preflight, which the server never allows. That's the CSRF defence for the cookie (tested).
  - **Passwords:** at least 8 characters, no composition rules; lockout after 5 wrong passwords for 15 minutes; sign-in endpoints are rate-limited per address (20/min). **No email is sent yet** (no verification, no "forgot password"): that needs a mail provider. With `OnCue__AllowedEmails` set (recommended), only listed addresses can create an account.
  - **Google** runs entirely on the server (`/api/auth/google` → Google → `/signin-google` → `/api/auth/google/done`). The web gets its cookie. A native app opens it in the system browser (`WebAuthenticator`: ASWebAuthenticationSession / Custom Tab, which Google allows; embedded web views aren't) and receives a **one-time code** on `oncue://auth`. Only the app that started the sign-in can trade it for tokens: it sent `SHA-256(verifier)` at the start and must show the verifier (PKCE-style), so another app that grabs the `oncue://` callback gets nothing. *Why server-side:* sideloading may change the bundle id, so a Google iOS client tied to it wouldn't work, and a free Apple ID has no Sign in with Apple or passkeys (entitlements).
  - **A Google account is never merged into an existing password account by email.** Without email verification anyone could have registered that address. Connect it while signed in (Settings → Account → Connect; native apps get a 5-minute ticket for the browser leg).
- **What syncs:** the document collections `sources`, `events`, `overlays`, `settings`, `manual`, `series`, `schedules`, `alarms`, `wakeup`, plus the calendar links (`secrets`). **What doesn't:** `alarmruntime` and `reminders` (what this device has armed or scheduled), the theme and the language (device preferences outside the store). Event occurrences sync too, so a file-imported calendar shows up everywhere and the web shows the same thing straight away. Each device still refreshes subscriptions itself; ids are deterministic, so the results match.
- **Fly.io is the managed alternative** (`fly.toml`, launched from the dashboard's "Launch from GitHub" on `main`, Auto Deploy on push): the same image, one always-on 512 MB machine with the volume on `/data`, health check `/healthz`. Fly's first deploy of an app with a volume creates exactly one machine, which is what SQLite needs; it must never be scaled up. Fly mounts volumes owned by root, so the image's entrypoint (`deploy/entrypoint.sh`) starts as root, hands `/data` to the non-root `app` user and drops privileges with `setpriv`; on a VPS the volume is already `app`'s. Tested in Docker with a root-owned and a normal volume: the server runs as `app` in both.
- **Calendar links on the server** are encrypted with Data Protection (purpose `OnCue.Sync.Secrets.v1`) before they're stored, and decrypted only when a signed-in device pulls them. They're never logged. This changes §6/§12: the links now also live, encrypted, on the user's own server, because the web can't refresh an imported subscription without them.
- **The sync engine lives in Core** (`OnCue.Core/Accounts`), on top of the existing generic document store, so no feature code changed:
  - `SyncingKeyValueStore` wraps the platform store. While signed in, every write to a synced collection first lands in a local `_outbox` (the newest value per item), then in the store. `SyncingSecureStore` does the same for calendar links, without copying the value into the outbox (the web's outbox isn't encrypted). One gate covers local writes, server writes and outbox clean-up.
  - **Server:** every accepted change gets the account's next version number; a device pulls everything after its cursor and skips its own changes (`device` id). **Per item the newest `updatedAt` wins** (every user document has one; event occurrences don't, so there the last write wins). An older change is rejected and the server's version goes back to that device. Identical writes (two devices refreshing the same feed) get no new version, so nothing bounces back and forth. Deletions are tombstones.
  - **Server changes never overwrite an item with a local change still waiting:** that change goes up first, and the newest wins on the server.
  - **When:** push 2 s after a change; push and pull at start, on resume, every 2 minutes while running, and in background refresh (Android job, iOS BGAppRefresh) before the calendar refresh and the alarm re-arm. After a pull, `CalendarStore`, `AlarmService` (then re-arm) and `WakeUpService` reload from storage.
- **The first link never loses data (the user's main requirement):**
  - Account empty → everything on the device goes up (the iPhone, first). Device empty → everything comes down (a new browser).
  - **Both have data → the person chooses:** *Keep both* (recommended: everything comes down, everything only on this device goes up, nothing is deleted, and where both have the same item the **account's** version wins, because that's what the other devices show) or *Use my account only* (this device's synced data is cleared first; confirmed in a sheet).
  - A merge only adds: tombstones are ignored during it. It's idempotent, so after a failure ("Try again", or the next start) it simply runs again.
  - Signing in again after the tokens expired carries on where it was. Signing out keeps the device's data, or clears it as a second choice (for a shared computer).
- **Deleting the account** removes the user and every stored document on the server; the device keeps its data.
- **The server address:** the web uses its own origin. Native apps use the build's `OnCueServerUrl` (MSBuild property → assembly metadata; CI passes the repository variable `ONCUE_SERVER_URL`), changeable on the sign-in screen. **https only** (iOS ATS and Android block plain http anyway).
- **API status codes stay as they are:** the status-code pages middleware is switched off under `/api`, because it turned a 401 into the not-found page (and a POST into a 400).
- **UI:** Settings → Account (signed out: what it does and that nothing is lost; linking: progress; the merge choice; signed in: email, sync status with "Sync now", sign-in methods, sign out, delete), the sign-in / create-account page (`/account/signin`), and "Already use OnCue? Sign in" on the first onboarding screen. Signing in from onboarding into an account that already has calendars or alarms skips the rest of onboarding. The Google "G" (`img/google-g.svg`) keeps Google's own colours, as their branding rules require; it's an image, not CSS, so `brand.css` stays the only place with colour values.
- **Not done (later):** email verification and password reset (need a mail provider), passkeys and Sign in with Apple (need a paid Apple developer account), live push of changes (SSE/WebSockets; polling every 2 minutes is enough for one person), sharing (M17), multi-instance servers.
