# M26: Phone feedback, round 3 (plan)

Planned 2026-12-04 from the user's iPhone feedback. Work on a new branch `m26-phone-feedback-3` from `main` (9f711e4).

There are four parts, done in this order: 1, 2, 3, 4. Parts 1 and 2 both change `Platforms/iOS/IosAlarms.cs`, so 2 comes after 1. Part 3 is only CSS. Part 4 covers the widgets. Parts 1, 2 and 4 can only be checked on the iPhone, so one sideload build comes at the end (Actions → iOS sideload build → Run workflow on the branch).

---

## 1. Alarms always ring through the phone's speaker

**What happens now.**
- **iPhone:** OnCue's own sound uses `Playback` with `DuckOthers` (`IosAlarmScheduler.StartRingingAsync`). `DuckOthers` also makes the session **mixable**: OnCue plays along with whatever audio is already active instead of taking over, and a mixable session goes wherever the active one sends the sound. `Playback` by itself never picks the ear speaker. iOS only sends sound there for a call or for an app that records (`PlayAndRecord`): a sleep tracker recording snoring, a baby monitor, a call or voice app left running.
- **The cause of "only the ear speaker, at full volume" (user, 2026-12-04):** with such a session active, OnCue's alarm went along with it into the ear speaker. That also explains why it happened only sometimes. Which app it was isn't known; the route log below will record it next time.
- **iPhone, the system alarm (AlarmKit, the lock screen alert):** iOS plays its sound and chooses where it goes. No app can change that. Apple's Clock alarm has the same problem: on iOS 26 people report it ringing only in their earphones, even when they aren't wearing them.
- **Android:** a `MediaPlayer` with alarm attributes (`USAGE_ALARM`). Android plays that on the speaker *and* on any connected headset or Bluetooth device.

**Fix, iPhone** (`IosAlarms.cs`, `IosAlarms.Background.cs`):
- **The ring takes over the sound instead of mixing in:** `Playback` without `DuckOthers` or `MixWithOthers`. iOS then stops the other app's audio for the ring, and the route becomes OnCue's own: the speaker. (On an iPhone the earpiece plays along as the second stereo speaker, so both sound, and the bottom one is the loud one.) Music or a podcast pauses during the ring and is told it can resume afterwards (`NotifyOthersOnDeactivation`, already there).
- **Then OnCue checks where the sound goes** (`CurrentRoute.Outputs`), right at the start and every second while it rings (the ring timer already runs every second). If it isn't the built-in speaker (ear speaker, AirPods, headphones), OnCue switches to `PlayAndRecord` with `DefaultToSpeaker`, still not mixable and without the Bluetooth and AirPlay options, followed by `OverrideOutputAudioPort(Speaker)`. That's the only way iOS lets an app choose the speaker over AirPods and headphones. Then it checks again.
- If iOS still doesn't give the speaker, OnCue tries again at every route change and every few seconds, and the route log records it. iOS only refuses during a phone call; then the alarm plays in the call, as Apple's Clock alarm does.
- The same check runs when the route changes mid-ring (AirPods connected or disconnected, a call or Siri ending): an observer on `AVAudioSession` route changes, and `OnInterruption`.
- **To check on the phone:** whether the system alarm (AlarmKit) pauses OnCue's sound while it alerts, now that OnCue's sound no longer mixes (M25's open question 5g). OnCue resumes as soon as iOS hands the audio back (`OnInterruption`), and the route log records each pause.
- The silent keep-alive stays `Playback` and mixable: silent, it never gets in the way. The sound preview in the alarm editor keeps the normal route.
- Info.plist gets `NSMicrophoneUsageDescription` (en/nl `InfoPlist.strings`), because the recording mode needs it. OnCue never records and doesn't ask for the microphone itself. **To check on the phone:** does iOS show a microphone prompt or the orange dot when OnCue switches to that mode (AirPods connected)? If it prompts, OnCue asks at the first alarm save with its own explanation (as Android does for "Display over other apps"). Saying no doesn't change the sound, because playback works without the microphone.

**Fix, Android** (`AlarmRingService`):
- The ring's player gets `SetPreferredDevice(built-in speaker)` (Android 9+; on 8.x it keeps the alarm attributes, which include the speaker anyway). While it rings, an `AudioDeviceCallback` applies it again when Bluetooth or headphones connect or disconnect.
- Some phone makers still add the headset to alarms by policy. The speaker plays in every case.

**Route log (both phones).** Every ring records where the sound went (speaker, a Bluetooth device's name, headphones, ear speaker) when it starts and at each route change, and whether OnCue's own sound played or only the system alarm. Settings → About gets a **Last alarm** row: "07:15 · Speaker", "AirPods Pro" or "System alarm only". If an alarm rings in the wrong place again, that row shows where. Core: `RingRoute` (pure: list of outputs → label), with tests. The log stays on the device (not in `SyncCollections`).

## 2. Always bring OnCue to the front when an alarm rings

**Android: already in place; check every case and close the gaps.**
- With "Display over other apps" and full-screen alarms on (both already show as problems on the Alarms page when off), `AlarmRingService` posts the full-screen notification and `BringBackOnTop` opens the ringing screen, then brings it back each time you leave it.
- Gap: the first bring-to-front waits for the first tick (0.5 s). It moves to the ring's start.
- Check each case on the emulator: screen off, locked, home screen, another app, OnCue on another page, OnCue swiped away, after a restart.

**iPhone: no app can bring itself to the front.** iOS has no API for it (Alarmy can't do it either). This part adds what iOS does allow:
- **The system alarm's Stop opens OnCue** (5f in M25, not done then): an App Intent with `openAppWhenRun` set as AlarmKit's `stopIntent`. Stopping the system alarm (lock screen, banner or Dynamic Island) then opens OnCue on the ringing screen with the mission, after Face ID when the phone is locked, and starts OnCue if it wasn't running. The second button stays Snooze where the alarm allows it, and becomes **Open OnCue** otherwise. If iOS won't open the app from the stop intent, the **Open OnCue** button (`secondaryIntent`, Apple's documented pattern) does it instead.
- **Blocker (DECISIONS §17):** App Intents need `Metadata.appintents` inside OnCue.app, and only Xcode makes that, for a target it builds. **Spike first (CI, then the phone):** compile the intent into the AlarmKit bridge with const values, and run Xcode's `appintentsmetadataprocessor` in the iOS workflows to put the metadata into OnCue.app. Plan B: a stub Xcode app target with the same Swift module, whose metadata is copied in. The workflow checks that `Metadata.appintents` lists the intent.
- If neither works on the phone, the iPhone keeps what it has now (the system alarm that keeps coming back, OnCue's own sound, the "Tap to stop" banner every 30 s), and DECISIONS records that iOS can't be brought to the front.

## 3. The project ring's earlier animation

- **Since M22** (573b625, 3 Dec): `oc-ring-fill` fills the project hero ring from empty every time it's drawn, and at 100 % a celebration icon bursts on its corner (`project-hero-celebrate`, with a haptic).
- **Before** (M19 to M21, up to f8400e5): only a transition. The ring grows from the old percentage to the new one with the spring ease.
- First I compare both in the browser at phone size (main next to a worktree at f8400e5), ticking a project's tasks up to 100 %, to make sure that is the difference you saw.
- Then the hero ring goes back to the earlier version: `.project-hero-ring` comes out of the `oc-ring-fill` rule (`css/plan.css`) and the celebration icon over the hero is removed. The haptic at 100 % stays, and the small rings on the Plan tiles keep the M22 fill.

## 4. iPhone widgets: "Can't reach OnCue's data"

**What it means.** The widget extension found no App Group container (`SharedStore.container` is nil). The fix of 3 Dec only made the widget say so. Your phone decides the next step: **Settings → About → Widgets** in OnCue, and the installer you used.
- "Updated …": the app reaches the group but the widgets don't. The extension's signed profile has no group, or a group with a different name.
- "Not connected": neither side does. The installer granted no App Group at all.

**Fixes on OnCue's side (whatever the row says):**
- **4a. Show the cause.** The Widgets row gets an i with the groups in the app's profile, the groups in the widget extension's profile (OnCue reads `PlugIns/OnCueWidgets.appex/embedded.mobileprovision` from its own bundle), the group OnCue writes to, and whether it's shared. The widget itself names the case: "Widgets have no App Group" or "Not the same App Group as OnCue".
- **4b. Pick a group both sides have.** Today each side takes the first usable group from its own list, so with more than one group they can end up in different ones. `AppGroups.Candidates` puts the groups found in both profiles first, and `SharedStore.swift` does the same. Core tests.
- **4c.** The extension uses a group from its own profile even when the folder doesn't exist yet (it creates the folder), instead of skipping it.

**If the extension gets no group at all,** the installer is the cause and nothing in OnCue can fix it: iOS gives a widget no other way to read the app's data.
- **The user installs with Sideloadly.** Its changelog, home page and FAQ never mention App Groups (read 2026-12-04). They only mention removing extensions, and custom entitlements for paid developer accounts (a Patreon feature). So it most likely signs the widget extension without a group: the widget runs, but has no shared folder. 4a confirms this in one look.
- AltStore (and SideStore) were made to register the groups an app asks for, for the app and its extensions; OnCue already reads the `ALTAppGroups` names AltStore writes. The test: install the same .ipa once with AltStore and see whether the widgets fill.
- A free Apple ID allows 10 App IDs per 7 days; OnCue with its widgets uses 2 per install.
- `docs/ios-sideload.md` will say which installer keeps the widgets working.

---

## Done when
- Android, iOS and web build; `dotnet test` passes (Core and Web).
- CHANGELOG entry; DECISIONS §34 (speaker route and the recording category, the iPhone and the front with the spike's result, the hero ring, shared widget groups; §17 updated if the intent works); checklist `docs/test-checklists/m26-phone-feedback-3.md`. Every new string in `Strings.resx` and `Strings.nl.resx`; widget strings regenerated with `tools/gen-widget-resources.py`.
- **Checked here:** part 3 in the browser; on the Android emulator, the speaker route (`dumpsys audio` shows the alarm's output device) and bringing to the front in every case.
- **Only on your phones:** everything on the iPhone (AirPods connected, wired headphones, nothing connected; a ring in the background and when locked; Stop opening OnCue; the microphone prompt or dot; the widgets), and Android with real Bluetooth.
