# Changelog

## Fix: two tabs could mix up accounts (2026-12-25)
Web only. The decisions are DECISIONS §43. When you signed out in one tab and someone else signed in there, a second tab that was still open could **put the first person's data into the other person's account**, bring data back after "Clear this device", and delete or sign out the wrong account. It has been possible since accounts exist (M15).

- Other open tabs now load again as soon as someone signs in or out, so nothing of the previous account stays on screen.
- A tab whose account isn't signed in here any more can't write, sync, sign out or delete anything. The server refuses it too.
- Coming back from Google with another account no longer sends the linked account's changes there.
- A tab that was open before this update keeps the old behaviour until it's loaded again. The phone apps never had the problem and work as before.

### Tests
- Web: 105 (was 94): `TwoTabsTests` runs two real clients on one store and cookie jar: background writes, the old sync position, delete, sign out, a switch in the middle of a sync, signing in again, a leftover waiting change, a signed-out tab, a Google-style switch, and the server's check. Six of the first seven failed before the fix. Core: 651 (was 649).

### Verified
- **In the preview browser with two tabs:** signing out and clearing in one tab empties the other at once; after another account signs in, both show that one. With the signal between tabs blocked, ticking off a task in the old tab wrote nothing, and the tab loaded again into the right account.
- Android and iOS compile.

## Fix: iPhone builds fail on a new .NET workload (2026-12-25)
The decision is DECISIONS §42. Only the GitHub Actions workflows change, not the app or the server.
- The iOS sideload build and the simulator smoke test work again: they use Xcode 27.3, which the newest .NET iOS workload needs.
- Both workflows now install a fixed workload version (10.0.405.2) that belongs to that Xcode, so a new workload can't break them any more.

### Verified
- Both workflows by hand on a branch (runs 51709444050 and 51709447231): green. The unsigned `.ipa` (27 MB) has the AlarmKit bridge, the widgets and the Stop intent; in the iPhone simulator (iOS 27.2) the app stays up and shows the welcome screen.
- **Not verified:** this `.ipa` on a real iPhone.


## Forgot password and email confirmation (2026-12-25)
The decisions are DECISIONS §41; the checklist is `docs/test-checklists/password-reset.md`. **Mail is off on the live server until the Resend key is set** (`docs/deploy.md`, "Mail"); until then nothing changes for anyone.

- **Forgot password?** on the sign-in screen sends a link to choose a new password. It works once, for an hour. The answer is the same whether or not the address has an account.
- A new password **signs out every device at once** and ends a lockout after wrong guesses. The devices keep their data and sync again after signing in.
- **New accounts get a mail to confirm the address.** It's never required: Settings → Account shows "Not confirmed yet" with **Send link**. Resetting a password confirms the address too.
- Mails in English and Dutch, in the app's language.
- Ended sessions (also of a deleted account) are refused straight away. Before, a stolen session could go on for up to an hour.

### Tests
- Web: 94 (was 56): `AccountMailTests` (the whole flow with a phone, a browser and a fake sender; a Google-only account that gets a password; an expired, used, earlier, changed and someone else's link; an unknown address; too short a password; the lockout; limits; confirming; mail half set up; nothing private in the logs), what goes to Resend and how its errors are read, and the mail's colours. Core: 649, unchanged.

### Verified
- **Web in the preview browser, phone size, with mails written to a folder:** sign up, forgot password, the link, a too-short and a good password, "Sign in again" on the session that was open, the used link and asking for a new one, signing in with the new password; in Dutch: signing up, the mail, confirming, and the row gone afterwards.
- Android and iOS compile.
- **Not verified:** real mail through Resend (needs the account, DNS and key), and the iPhone and Android apps themselves.

## Open sign-up and the .NET security update (2026-12-25)
The decision is DECISIONS §40.
- Anyone can create an account on oncueapp.nl; the allowed-emails list is gone from the live server.
- ASP.NET packages 10.0.16 (security advisories on 10.0.15).

## Create an account from the welcome screen (2026-12-25)
- The first screen offers **Create account or sign in** (it said "Already use OnCue? Sign in", so a new person didn't see that they could make an account).
- After creating an account or signing in there, setup goes on with **Add your calendar** instead of showing the first screen again.
- English and Dutch.

### Verified
- **Web (Release build, Production, empty database, open registration) in the preview browser, phone size:** welcome → Create account → signed in and synced → Add your calendar. Before the change, with the same account pages: sign out, a wrong password ("Wrong email or password."), sign in again.
- **Not verified:** the iPhone and Android apps.

## Fix: rate limits shared by everyone on Fly.io (2026-12-25)
The decision is DECISIONS §39. Server only: the apps don't change.

- On Fly.io the server took Fly's own address for every visitor's. The limits per address (20 sign-ins a minute, 30 calendar links a minute, 30 sound imports an hour) were therefore one limit for everybody together: one busy or hostile visitor could keep all others from signing in. They now count per visitor.
- Sending a made-up address in a header doesn't give a fresh limit, on Fly.io or on a VPS behind Caddy. The VPS set-up works as before.
- Addresses are still only used in memory for the limits, never logged or stored.

### Tests
- Web: 56 (was 46): `ClientAddressTests` sends the headers as Fly and as Caddy pass them on, with and without forged ones, to all three limits. The Fly tests failed before the fix.

### Verified
- What Fly does with real and forged headers, on its own echo service (`https://debug.fly.dev`).
- The built server (Release) started twice with the container's environment variables, as on Fly and as behind Caddy: each visitor their own limit, forged headers ignored, no address in the logs or the data folder.
- **Not verified:** the live app after a deploy, and a real Caddy (its documented default was used).

## Stop-alarm animations (2026-12-12)
The decisions are DECISIONS §38; the device checklist is `docs/test-checklists/stop-animations.md`. The animations themselves come from the brand kit (`branding/stop-animations`).

### When you stop an alarm
- After **Stop** (or a finished mission) an animation covers the ringing screen and hands over to **Today**: **Greeting** (a sunrise in the morning, the sun in the afternoon, the moon in the evening, with "Good morning" and the date), **Hush** (the OnCue bells ring out and go quiet, then fly into today) or **Tear-off** (the alarm flips away like a calendar page and today's page is underneath, with the first event still to come). A tap skips it.
- The **Stop button** presses in, pulls into a circle and draws a check; the clock and the rest of the ringing screen step back.
- **Settings → Appearance → When an alarm stops**: Auto (Hush for quick alarms, the greeting for the rest), Greeting, Hush, Tear-off or Off, with **Try it**. Off, and reduced motion, keep the "Alarm stopped" screen.
- The **wake-up check** time is now a toast on Today when an animation played.
- English and Dutch.

### Tests
- Core: 649, Web: 46, unchanged (the work is UI only).

### Verified
- **Web (Release) in the preview browser, phone size:** the setting's sheet and Try it (the greeting over Settings, removed afterwards); a test alarm with a math mission (greeting over the solved mission, then Today); Tear-off after a mission; a test alarm without a mission (the press, the orb exactly on the bell at 187.5 × 266.6, the strip and the flip, then Today with the overlay gone). No console errors.
- Android (Release) and iOS (compile check) build.
- **Not verified:** real phones (the WebView's 3D flip, smoothness, the toast after a check).

## Milestone 28: Wake-up check (2026-12-11)
The decisions are DECISIONS §37; the device checklist is `docs/test-checklists/m28-wake-up-check.md`.

### Are you awake?
- **Wake-up check**, per alarm in the editor (under Snooze) and per automatic alarm rule: off by default, or 3 / 5 / 10 / 15 minutes. That long after you **stop** the alarm (mission done, or Stop), OnCue asks **"Are you awake?"**.
- **I'm awake** within 2 minutes ends it. Otherwise the alarm **rings again** as itself (same sound, mission and snooze rules), with "Missed wake-up check" on the ringing screen. Stopping that ring asks again.
- Where it asks: on Android a heads-up notification on its own channel "Wake-up checks", and on the iPhone a time-sensitive notification. Both have an **I'm awake** button that answers without opening OnCue. Inside OnCue a sheet asks, with the countdown to the ring again, also over the ringing screen's "Alarm stopped". That screen shows when the check comes ("Wake-up check at 07:05").
- Snooze and test alarms don't ask. Answering a wake-up alarm's check quiets the rest of that morning's series. A rule's check goes only to its last alarm and to alarms with a mission.
- An alarm with a check always stops in OnCue, like one with a mission: on the iPhone (iOS 26) the system alarm's lock-screen Stop brings it back until you stop it in OnCue, so OnCue knows when to ask.
- The ring again works for one-off and quick alarms too. A quick alarm stays in the list until its check is answered.

### Fixed on the way
- The ringing screen stays on "Alarm stopped" after Stop. A new ring while it shows (the ring after a missed check, or another alarm) now turns it back into the ringing screen; before, the alarm sounded behind "Alarm stopped".

### Tests
- Core: 15 new tests (stopping asks and arms the ring again; no check, snooze or test: no question; I'm awake ends it; a missed check rings again, marked, and the next stop asks again; turning it off or deleting drops it; restart; a re-arm just before the ring keeps it a missed check; quick alarms stay while a check waits; stopping in OnCue, follow-ups and the ring window; iPhone system alarms; a wake-up series quieted by the answer; older stored data; rules on the last or mission slots; an edited check kept). 649 in total with the iPhone loudness fix.
- Web: 46, unchanged.

### Verified
- **Android emulator (Pixel 7, API 36, Release build):**
  - A quick alarm with a 3-minute check rang; Stop showed "Wake-up check at 11:13 PM".
  - The question (exact alarm at 23:13:18) and the ring again (23:15:18) were armed to the second. "Are you awake?" came as a heads-up with I'm awake.
  - Unanswered, the alarm rang again with "Missed wake-up check". The next Stop asked again (11:50 PM), and I'm awake on the notification cancelled the ring again.
  - On the "Alarm stopped" screen, the in-app sheet came up with its countdown, and a new ring turned the screen back into the ringing screen. Both were broken before this run and fixed in it.
- **Web (Release) in the preview browser:** the editor and rule settings; a stored check brought up the sheet with its countdown; I'm awake cleared it and showed "You're up".
- Android (Release) and iOS (compile check) build.
- **Not verified:** real phones. iOS hasn't run at all: the notification, its I'm awake action and the lock-screen Stop of a system alarm with a check.

## Fix: iPhone alarm quiet on the lock screen, gradually louder (2026-12-11)
- **What you saw:** with OnCue in the background and the phone locked, the alarm wasn't loud with the volume at 100 %, until you tapped Snooze or Stop; then it was loud at once. And "Gradually louder" sounded loud from the start.
- **Cause:** the system alarm on the lock screen plays its own sound at the **Ringtone and Alerts** volume (Apple confirms no app can change it), and while it plays iOS turns other sound down, OnCue's included. Snooze or Stop ended it, so OnCue's sound came back at full volume.
- **Fix:** the system alarm stays on the lock screen with Stop and Snooze, but while OnCue rings the alarm itself, the system alarm plays silence. Only OnCue's own sound plays, at full volume. The backup system alarms keep their sound, so if OnCue is closed the alarm still rings. If OnCue's sound hasn't started a moment after the system alarm shows, OnCue starts it. When the system alarm appears, OnCue restarts its own sound right after it (a gap of a fraction of a second, like the quiet first second you noticed in Alarmy), so iOS doesn't count it as sound to turn down.
- **Gradually louder** now starts really quiet and rises evenly over a minute (it started at about a third of full and the ear heard that as nearly full). Same on Android. It works on the lock screen too now that the system alarm is silent.
- **Built:** iOS (compile check). 633 of 634 Core tests pass; the one widget test needs the main checkout's `.git` folder and can't run in this separate work folder.
- **Not verified:** on an iPhone. The big open question is whether iOS also turns OnCue down for a system alarm that plays silence; checks in `docs/test-checklists/m26-phone-feedback-3.md`.


## Milestone 27: Custom alarm sounds and vibration (2026-12-11)
The decisions are DECISIONS §36; the device checklist is `docs/test-checklists/m27-custom-sounds.md`.

### Your own alarm sounds
- **Alarm editor → Sound → Add a sound** (also in automatic alarm rules). Imported sounds sit under the built-in four, with their length and where they came from; the **…** renames, previews or deletes one.
- **From a file**, on iPhone, Android and the web: an **MP3** is kept as it is (up to 20 minutes). From a **video** (MP4, MOV) only the sound is kept, converted to MP3 on the phone itself (up to 10 minutes of video); other audio (M4A, WAV…) is converted the same way. Quiet phone videos are made louder. On the iPhone the picker offers Photo Library, Take Video and Files; Take Video asks for the camera with OnCue's own text (without it iOS would have closed the app).
- **From a link** (signed in): YouTube, SoundCloud and the other sites yt-dlp knows, or a direct link to a sound or video file. Your OnCue server fetches the sound, turns it into an MP3 and sends it to the phone; nothing is kept on the server. Live streams and anything over 20 minutes are refused, and every failure has its own message ("YouTube refused the server", "not available", "too long"…).
- **Imported sounds stay on the device that imported them.** An alarm synced to another device shows "Not on this device" there and rings Sunrise; so does an alarm whose sound was deleted.
- **iPhone:** OnCue's own ring plays the whole sound. A system alarm (OnCue closed) plays its first 29 seconds, the most iOS allows. **Android** plays the whole sound in every case.

### Vibration patterns
- **Vibration** under Sound: Off, Basic (as before), Heartbeat, Rapid, Ticktock, Waltz, SOS, Long and Rising (starts soft and builds up), each with its rhythm drawn. Picking one plays five seconds of it.
- Android plays the patterns exactly, with stronger and softer beats where the phone's motor can. The iPhone plays the same rhythm with its standard buzz while OnCue rings; a system alarm vibrates the iOS way. Alarms made earlier keep Basic.

### Server (update needed for links)
- `POST /api/sounds/import` with yt-dlp, ffmpeg and Deno in the Docker image (`docs/deploy.md`: rebuild without the cache to update yt-dlp, what helps when YouTube refuses the server, limits). Links into private networks are refused, 30 imports an hour per address, and the log has the site, never the link. The ICS proxy's protection against private addresses is now shared (`Net/PublicHttp`).

### Tests
- Core: 32 new tests (patterns: Android waveform with intro and loop, the preview, iPhone pulses never closer than its buzz, the browser list ending on a whole loop; the sound library: keep, refuse non-MP3 / too long / too large, rename, delete, restart, device-local; MP3 recognition with a chance frame header in a WAV; link parsing and site names; the pattern and an imported sound's system clip reaching the ring; a wake-up alarm keeping a picked pattern). 633 in total.
- Web: 13 new end-to-end tests of the link import with faked yt-dlp, ffmpeg, DNS and downloads (title, length and site come back; yt-dlp never gets its catch-all extractor; direct files skip yt-dlp; private networks refused before anything runs; yt-dlp's messages mapped to reasons; too long, no audio, no tools; signed-out refused; links scrubbed from logs). 46 in total.

### Verified
- **Web (Release) in the preview browser:** the Sound section and the vibration sheet; picking SOS sent one SOS loop to `navigator.vibrate`; a generated WAV and a real **MP4 (H.264 + AAC) recorded in the browser** were converted to MP3 and stored (the file starts with an MPEG frame); rename, two-tap delete; an alarm saved with the imported sound and Waltz kept both; its test alarm played the imported file and vibrated in Waltz. Found and fixed on the way: the converted MP3 never reached .NET (the stream reference), and a WAV was taken for an MP3.
- **Android emulator (Pixel 7, API 36, Release build):** Add a sound opened Android's document picker filtered to audio and video; a 2-second MP4 (H.264 + AAC) from Downloads was converted and added ("0:02 · from a video"). Its preview and a test alarm played it through `MediaPlayer` (usage alarm, mono 44.1 kHz: the converted MP3). Picking SOS made the motor play exactly SOS (usage alarm), and the test ring loops it.
- Android (Release) and iOS (compile check) build.
- **Not verified:** the iPhone (picker, conversion in WKWebView, the 29 s clip, the vibration rhythm); the Docker image with yt-dlp, ffmpeg and Deno (Docker wasn't running here: the endpoint is tested with faked tools only), and real YouTube/SoundCloud imports.

## Plan: show a tag's tasks (2026-12-08)
- **/plan's view switch has a chip per tag** (Work, School…) between Today and the projects. A tag shows every open task of the projects with that tag as plain task rows, with due date and project, so Professional projects' board tasks show up as plain rows. Done today folds away below; the header shows the number of projects and open / done / overdue (DECISIONS §35).
- **Quick add in a tag view** files the task into one of the tag's projects (the first one, or the one picked with the folder button), so it shows up in the list straight away.

### Tests
- 1 new Core test (`WithTag`: active projects only, case-insensitive, board tasks included), 601 in total.

### Verified
- Web (Release) in the preview browser: tag chips, the Work list across a Standard and a Professional project, quick add into a picked project, phone width. No console errors.
- **Not verified:** the Android and iOS builds (shared UI only, no platform code changed), and on a phone.
## Fix: quiet iPhone alarm, project confetti, Stop opens OnCue on every alarm (2026-12-04)
Feedback on the first M26 build (DECISIONS §34, "After the first iPhone test").

### The iPhone alarm was quiet with the volume at 100 %
- **Most likely cause:** M26 made OnCue's ring take the audio over (not mixable). In the background the system alarm (AlarmKit) alerts next to OnCue's sound, and a session that doesn't mix gets interrupted by it. What was left was the system alarm alone, at the **ringer** volume, while the volume OnCue holds at 100 % is the **media** volume. A second suspect: the recording mode used to reach the speaker can play quieter, and a route that iOS reported empty for a moment counted as "not the speaker" and switched to it.
- **Fix:** the ring mixes again (as in M11-M25), so the system alarm can't silence it. Only when the sound really doesn't come from the speaker (the ear speaker because a recording app holds the audio, AirPods, headphones) does it switch to the mode that takes the audio over and picks the speaker. An empty route decides nothing. After an interruption the sound comes back at once, mixing from then on.
- **Settings → About → Last alarm** now also says "interrupted" when iOS paused OnCue's sound, and "Stop opened OnCue" (next point). It turns orange when it was interrupted.

### Stop opens OnCue on every alarm
- As Alarmy does: **Stop** on any system alarm now opens OnCue on the ringing screen after you unlock (Face ID), not only on mission alarms. Alarms without snooze also get the **Open OnCue** button; alarms with snooze keep Snooze as the second button.
- The CI log of the build you tested shows the App Intent was in the app ("OpenOnCueIntent registered"). If OnCue still doesn't come to the front, the new "Stop opened OnCue" in Last alarm says whether iOS ran it: shown means iOS ran it but didn't open OnCue; missing means iOS didn't run it at all.

### The project confetti is back
- Ticking the last task of a project brings back the M22 celebration over the ring (the party popper), the ring fills again as in M22, and there's a confetti splash from the ring, the one Today shows when the day is done, a bit bigger. Reverts the M26 change to the project ring. Reduced motion turns it off.

### Tests and checks
- Core 600 (new: interruptions and "opened OnCue" are kept once per ring and shown; the newest ring gets the mark; every system alarm opens OnCue when the build can) and Web 33 pass. Android (Release), iOS (compile check) and web build.
- In the browser at phone size: ticking tasks in a project still throws the small sparks from the checkbox; the last one brings the popper and 20 confetti pieces over the hero.
- **Not verified:** everything on the iPhone (the loudness, the interruption, Stop opening OnCue). The checklist has the new checks.

## Milestone 26: Phone feedback, round 3 (2026-12-04)

The plan is in `docs/plans/m26-phone-feedback-3.md`; the decisions are DECISIONS §34.

### Alarms ring through the phone's speaker
- **iPhone, the cause of "only the ear speaker, at full volume":** OnCue's alarm mixed in with whatever audio was already active. An app that records (a sleep tracker, a baby monitor, a call app left open) sends that to the ear speaker, so the alarm went along with it.
- **Fix:** the alarm now takes the sound over instead of mixing in. Music or a podcast pauses for the ring and can be resumed after. When the sound still doesn't come from the speaker (AirPods, headphones), OnCue switches to the one audio mode where iOS lets an app choose the speaker, and checks again at every change and every second while it rings. During a phone call iOS keeps the alarm in the call, as Apple's Clock does.
- iOS may ask for the **microphone** for that mode. OnCue never records; the explanation says so. Saying no doesn't change the sound.
- **Android:** the alarm prefers the phone's speaker when Bluetooth or headphones are connected, and applies that again when one connects or disconnects mid-ring.
- **Settings → About → Last alarm** shows where the last alarm's sound went: "07:15 · Speaker", "AirPods Pro → Speaker" or "System alarm only". If an alarm ever rings in the wrong place, this row shows where.
- Still a limit: the system alarm screen's own sound (AlarmKit) goes where iOS sends it. OnCue's own sound is the one that's moved.

### OnCue in front when an alarm rings
- **Android:** the ringing screen now comes up as the ring starts (before, after the first half second). Checked on the emulator in every case below.
- **iPhone:** no app can bring itself to the front. What iOS does allow is new: on a **mission alarm**, **Stop** and the new **Open OnCue** button stop the alert and open OnCue on the mission (after Face ID when locked, also when OnCue wasn't running). Alarms without a mission keep Stop and Snooze. This needs App Intents metadata that the iOS build now makes with Xcode; without it, alarms work as before. Whether it works is the first thing to check on the phone.

### The project ring
- The ring on a project's page grows from the old percentage to the new one again, as before M22, without the burst icon at 100 %. The haptic at 100 % stays, and the small rings on the Plan tiles still fill up when they appear.

### iPhone widgets: "Can't reach OnCue's data"
- **What it means:** the widgets found no shared App Group, so they can't read OnCue's data.
- The Widgets row in Settings → About has an **i** listing the App Groups OnCue has, the ones the widgets have, the one OnCue writes to, and whether the widgets have it too. The widget names the case: "Widgets have no App Group" or "Not the same App Group as OnCue".
- With more than one group, OnCue and the widgets now pick one they both have. The widgets use a group from their own profile even before its folder exists.
- **If the widgets have no group, the installer is the cause.** Sideloadly most likely signs them without one; AltStore and SideStore register it. `docs/ios-sideload.md` says which to use.

### Tests
- 12 new Core tests: the route log (which outputs count as the speaker, the last ring's routes in order, repeats and the 40-entry limit, kept on the device across a restart and not synced), the shared App Group first and what Settings shows, and which system alarms open OnCue (only mission rings and their follow-ups, a new id when they start to). Core 598 and Web 33 pass.

### Verified
- Android (Release), iOS (compile check on Windows) and web build.
- **Android emulator (API 36):** the alarm's player plays on the built-in speaker (`dumpsys audio`: device 2 = Speaker, the player's preferred device is that port). The ringing screen came to the front within 2 s of the sound with OnCue on the home screen, on another OnCue page, behind another app, with the screen off (it woke over the lock screen), swiped away from recents (process gone), and after a reboot. Settings → About → Last alarm showed "10:08 PM · Speaker". No exceptions in logcat.
- **Web, in the browser at phone size:** the project ring went 0 → 50 → 100 % from its previous value, didn't refill from empty when the page opened, and showed no burst icon; the Plan tile rings still fill.
- **Not verified:** everything on the iPhone (the speaker with AirPods, headphones and a recording app, the microphone prompt, Stop opening OnCue, the widgets' groups), whether the stub Xcode build makes usable App Intents metadata (the Swift code and the workflows only run in CI), and Android with real Bluetooth or wired headphones (the emulator has neither). The checklist is `docs/test-checklists/m26-phone-feedback-3.md`.

## Fix: iPhone alarm volume not going up, no "OnCue was closed" notice (2026-12-03)
- **Cause:** OnCue only raised the volume when iOS reported it lower than 100 %. Since iOS 18 that reading isn't updated while OnCue is in the background, so turning the volume down went unnoticed. In front, it also skipped the hidden volume slider when the slider still read 100 %, though the slider can lag behind the buttons.
- **Fix (like Alarmy: a hidden system volume slider, pushed back up every second):** while OnCue rings, the volume is set to 100 % every second in the background, and whenever either reading is lower in front. The slider is nudged down a hair first, so iOS always applies it. The hidden view now sits inside the window, is put back if it isn't in one, and its slider is found however deep iOS nests it. After a call or Siri, the volume goes back up when the sound resumes.
- **Still a limit:** the system alarm screen's own sound (AlarmKit) plays at the ringer volume; no app can change that. OnCue's own sound is the loud one.
- **Removed:** the "OnCue was closed: your alarms still ring…" notification when OnCue is swiped away. Swiping it away mid-ring still brings the alarm back after 3 seconds.

### Tests
- No new tests: the change is iOS-only (UIKit). Core 586 and Web 33 pass; iOS and Android build.

### Verified
- Not on an iPhone: the iOS sideload build has to be installed first.

## Fix: iPhone widgets stuck on "Open OnCue once" (2026-12-03)
- **Cause (most likely):** the sideloading tool signs OnCue with your own Apple ID and can rename the App Group the app and its widgets share (for example by adding your team id). Both sides only tried three fixed names, so neither found the shared folder. The app then never wrote the widgets' data, and opening it changed nothing.
- **Fix:** the app and the widget extension now read the group the installer really granted from the signed profile in their own bundle (`embedded.mobileprovision`) first (`AppGroups` in Core, `SharedStore.swift`), then try the names from before. The app only takes a folder it can actually write to.
- **So it can be told apart next time:**
  - Settings → About has a **Widgets** row: "Updated 18:32", "Not updated yet", "Couldn't update" (with the reason), or "Not connected" (no shared App Group: the installer didn't grant one).
  - The widget itself says "Can't reach OnCue's data" instead of "Open OnCue once" when it has no shared folder.

### Tests
- 6 new Core tests (reading the groups out of a profile, the order of the candidates, the status after a failed write), 586 in total.

### Verified
- Core tests; Android Release and the iOS compile check (Windows); the widget gallery strings regenerated.
- **Not verified:** on the iPhone. The Swift change only compiles in the iOS sideload build. If the widget still says "Open OnCue once", the Widgets row in Settings tells which side is stuck.

## Fix: a ticked task that seemed to come back (2026-12-03)
- **Repeating tasks:** ticking off a task whose reminder repeats makes its next one straight away, with the same title. It showed up in the list without a word (for a task without a day, back in the same place), so the tick looked like it hadn't stuck. Now a toast says so: "Done. It repeats, next one: Sunday, 19:00", with **Undo** (opens the task again and removes the next one).
- **A tick during sync:** when another device's changes came in, the Plan was read again from storage; a tick saved during that read was undone on screen (it was stored, and came back at the next start). The read now starts over when something was saved meanwhile.

### Tests
- 2 new Core tests (the next one being reported, a tick saved during a reload), 580 in total.

### Verified
- Core and Web tests; the web and Android Release builds.
- Web, in the browser at phone size: a daily task ticked in the Plan list shows the toast with the next day and time; Undo brings the ticked task back and removes the next one. The reload test fails without the fix.
- **Not verified:** on the iPhone, where you saw it. Whether your task's reminder repeated (then it was the first cause) or the second cause, I couldn't tell from here.

## Milestone 25: Widgets and alarms that are hard to silence (2026-12-03)

The plan is in `docs/plans/m25-widgets.md`; the decisions are DECISIONS §33.

### Alarms
- **Fixed: an alarm that kept coming back without its mission.** After OnCue was closed while an alarm rang, the alarm came back later, but OnCue opened on Today and the follow-ups never ended. Now a ring that's still going always opens the ringing screen (on start and on every return to OnCue), and while it's going an orange **"Your alarm is still on"** banner on every page opens the mission. A finished mission no longer leaves a backup alarm that counts as a new ring.
- **iPhone: the system alarm screen always shows**, also while OnCue runs in the background (the full-screen alert on the lock screen, as in Alarmy). Stopping it without the mission (slide, volume or side button) starts OnCue's own sound and brings the alert back after 3 seconds. Swiping OnCue away mid-ring rings again within about 20 s.
- **Follow-ups when OnCue isn't running:** every 20 s for the first 5 minutes, then every minute up to 30 minutes (was every 2 minutes for 20 minutes). Every alarm's first ring is armed before any follow-ups, so tomorrow's alarm can't be pushed out.
- **Android: the ring survives being swiped away, killed or a restart.** The ring is saved and resumed, the ringing screen comes back, and a backup alarm restarts it within 10 s if the process dies. After 30 minutes the sound pauses for 5 minutes and comes back while the mission isn't done; after 3 hours it gives up.
- **"Show alarms over other apps"** (Android) is asked at the first alarm save with OnCue's own explanation. The Alarms page links to Samsung's and Xiaomi's battery setting where they apply, and on the iPhone says whether alarms ring as system alarms or as notifications.

### Widgets
- **Up next** (Android 2×2 to 4×4; iPhone small, medium, large, lock screen): the current or next event with "in 25 min" or "Now · until 10:30", the time, the room and floor (or Online), the calendar colour and the alarm mark; wider and taller sizes add the next events or today's agenda and "3 tasks today". After the last event: "Nothing more today" with tomorrow's first.
- **Next alarm** (Android 2×1 to 2×2; iPhone small and lock screen): the day and time, the label or "Your day starts with … at …", the rest of a wake-up series and a skipped day.
- **Tasks** (Android 4×2 to 4×4; iPhone medium and large): today's tasks, then Anytime, with a check that ticks one off, "+3 more", and + for quick add.
- Taps open the right place: the event's or task's sheet, Alarms or Automatic alarms, quick add on Plan (`oncue://open/...` links).
- The widgets follow OnCue's language, the phone's light or dark theme and the clock: countdowns and Today/Tomorrow stay right without opening OnCue. After a day without OnCue they say "Open OnCue to update".
- On the iPhone a tick in the widget reaches OnCue (and the other devices) when OnCue is next opened.

### Tests
- 55 new Core tests: the ring guard and the stuck-ring fix, the follow-up spacing and budget, the widget snapshot (current and next, rooms, all-day, alarms and skipped days, tasks, DST, Dutch, which widgets reload), the redraw moments, day words after midnight, the links, the widget service (debounce, language, midnight, queued ticks), and the generated widget resources. 578 in total; 33 Web tests unchanged.

### Verified
- Core and Web tests; the Android Release, iOS (compile) and web builds.
- Android emulator (Release build): the widget gallery shows "OnCue · 3 widgets" with names and descriptions; all three placed on the home screen and drawn in the light and dark phone theme (Paper or Midnight, rounded corners, Midnight + on the orange button). Next alarm "No alarms set", Up next "Add a calendar". On Tasks, two tasks added in OnCue appeared in the widget; ticking one in the widget showed it ticked and struck through, folded it away, and OnCue had it done ("Done today: 1"). Tapping a task opened its sheet, + opened Plan with quick add focused, and `oncue://open/alarms/automatic` opened Automatic alarms. A widget tap during onboarding stays on Welcome, by design.
- **Not verified:** everything on real phones (`docs/test-checklists/m25-widgets.md`), including all of the alarm part (5a–5e). Up next with real events, resizing, the minute countdown and midnight on Android. **The iOS widget extension:** the Swift code has never been compiled (it builds only in the CI step "Build the widget extension"), and whether sideloading keeps the App Group is the go/no-go on the phone. Google sign-in with the `oncue` scheme now registered for links. The spikes 5f (AlarmKit stop button running an OnCue action) and 5g (diagnostics build).

## Calendar: Timeline view and cleaner phone timelines (2026-12-03)
- **Timeline view:** the coming days as one scrolling list, first in the switcher (key `L`). Each day has its date on the left, which stays in sight while you scroll through that day (tap it to open the day). Events are cards in their calendar's colour with the time and rooms. Free days in a row fold into one line ("Sat 5 – Sun 6 Dec · Free"), weeks and months get a header with the week number, and today has a now marker. More weeks load as you scroll; **Earlier** shows the two weeks before.
- **Cleaner timelines on the phone:** no colour bar on the left of events in the day and week views. The block itself carries the colour (stronger fill, fine edge, title in a shade of the colour). Past events are dimmed.
- **Phone week view:** events side by side in a narrow day column show just their block instead of one letter per line; long words are hyphenated where the phone can, or fade out at the edge.
- See DECISIONS §32.

### Tests
- 6 new Core tests for the timeline list (folding free days, week and month headers, events over midnight, week numbers, the now marker) plus the new view in the view tests, 523 in total; 33 Web tests unchanged.

### Verified
- Core and Web tests; the Android, iOS (compile) and web builds.
- Web, in the browser, with an imported test calendar: the Timeline at 375 px (dark and light) and at 1280 px, the sticky date, free lines and free weeks, loading more by scrolling, Earlier, Today, `D`/`L`, a date opening its day; the day and week views at 375 px without bars, thin side-by-side events, past events dimmed.
- **Not verified:** real phones (`docs/test-checklists/calendar-timeline.md`); hyphenation (the preview browser has no hyphenation dictionary, so long words faded there); Dutch on screen.

## Milestone 24: Phone feedback, round 2 (2026-12-03)

Fixes and changes from using OnCue on the iPhone. The plan is in `docs/plans/m24-phone-feedback-2.md`.

### Calendar
- **Alarm marks on events:** an event that a wake-up alarm wakes you for shows a small alarm with the first ring time (struck through when that day's alarms are off). Shown on the day and week timelines and on event cards (in the phone week view only the icon, above the title). Days that are skipped, holidays and alarms that already rang get no mark.
- **Change the alarm from the event:** the event sheet has a **Wake-up alarm** section with the ring times (they open the alarm), and a **First alarm** stepper that moves the alarm for **this one** or **the whole series**. "Back to the rule" removes your own time.
- **Mark an event as online** (this one or the whole series), for example a class that moves online. The event then shows Online everywhere, and wake-up alarms use the rule's time for online events. If the rule has no online time, the sheet says so and links to the rule.
- The **now-line** is always on top of events (on iOS it went under them).
- **Event descriptions** stay inside their box, links can be tapped and show only the domain (`teams.microsoft.com`), and lines of underscores become a divider.

### Today
- **Next alarm** instead of "Tomorrow": today, tomorrow, a weekday or a date. For a wake-up alarm the card shows the event and its ring times, with **Skip {day}**; for your own alarm its name and repeat, with **Skip once** or **Turn off**. A skipped day stays on the card with **Undo**.
- **General tasks** (those without a day or project) show under Tasks, up to five, with a link to the rest.
- **Notes:** pinned notes first, then the latest general notes (up to four), with **New** and a link to all of them.

### Alarms
- **Your own alarms come first.** The wake-up rules and the coming days are behind **Automatic alarms** (with the next one on the row), a page of their own (`/alarms/automatic`) with the days, their switches and the rules.
- The "leave OnCue open" note on the iPhone is behind an i in the page header.

### Fixed
- **Page changes** no longer slide the page over the tab bar and the + on phones for a moment.
- **Scrolling a note while the keyboard is up** no longer jumps: the iPhone's keyboard height jittered with every scroll and each change moved the page.

### Tests
- 30 new Core tests (description links, online and own alarm times in the planner and service, the alarm marks, the next alarm, notes on Today, documents saved before M24), 497 in total; 33 Web tests unchanged.

### Verified
- Core and Web tests; the Android, iOS (compile) and web Release builds.
- Web, in the browser, dark, at phone size: a page change slowed down (the tab bar stays on top), the now-line over an event, the mark on an event and its sheet (whole series +5 min moved the mark and the ring times, back to the rule), online on and off, a Teams description (domains, divider, no overflow), the Alarms page and Automatic alarms, Today with the next alarm (own alarm, after Skip once the wake-up alarm, after Skip Tomorrow the next own alarm, Undo), general tasks and a note.
- **Not verified:** anything on real phones (`docs/test-checklists/m24-phone-feedback-2.md`), including the keyboard fix, which only shows on an iPhone; light theme; Dutch on screen; the desktop layout of the new parts; sync of the online mark and own alarm times between devices.

## Calendar: Day, Week, Month and Year views (2026-12-03)
- **Why the Calendar opened in the day view:** the view wasn't a choice. A phone, or a window narrower than 900 px, always got the day; the month view wasn't remembered; and tapping a day in the month opened that day.
- The Calendar now has a **Day · Week · Month · Year** switcher (in the header on a computer, under the title on a phone). The choice is remembered on the device; until then a computer opens the week and a phone the day. Keys `D`, `W`, `M`, `Y`; the arrows move by a day, week, month or year.
- **Year view:** twelve small months with a dot on busy days; a month's name opens the month, a day opens the day. The Calendar tab comes back in the view you picked.
- **Week view on a phone:** seven narrow columns with titles only.

### Tests
- 18 new Core tests (`CalendarViewTests`: moving by the period, stored names, defaults, keys), 485 in total.

### Verified
- Core tests, the web and Android Release builds.
- Web, in the browser, dark, at desktop and phone size: switching all four views by click and key, the choice surviving a reload, year → month → day drill-down, the arrows per view, Today, the compact week and the year at 375 px without sideways scrolling.
- **Not verified:** on real phones (iOS and Android), light theme, Dutch on screen, iOS compile.

## Fix: sync on devices signed in since milestone 15 (2026-12-03)
- **Sync now** said "Something went wrong on the server" on a device that signed in before the Plan tab existed: its saved account state had no list of synced collections, which loaded as null and broke off every sync after sending, before fetching. The state now loads, and the device fetches the Plan data it missed.
- The existing test simulated that device with an empty list; it now leaves the property out, as milestone 15 did. 33 Web and 467 Core tests pass. **Not verified:** on the iPhone itself.

## Milestone 23: Task reminders (2026-12-02)

### Reminders on tasks
- A task can have a **reminder**: a notification on its moment, unless it's ticked off first. Quick choices (in 1 h, this evening, tomorrow 9:00, the task's day, 1 h before its event) or **Custom**.
- **Custom** has what a phone's Reminders app has: date, time (or none: 9:00), an early reminder (5 minutes to a month before, or any number of minutes, hours, days, weeks or months), repeat (hourly to yearly, weekdays, weekends, or custom: every N, chosen weekdays, dates in the month, "the last weekday", months) and an end date.
- **Repeating tasks:** ticking one off adds the next, with its steps unticked; unticking takes it back. An unfinished one stays overdue instead of going back to its project.
- The reminder moves along when the task's day changes. Tapping the notification opens the task; Snooze, Got it, quiet hours and the pause switch work as for events. A finished project's tasks stay quiet.
- Rows and board cards show the time with a bell, or the repeat icon.

### Fixed
- **Pick a date** did nothing on a computer: clicking it only focused a hidden date field. It now opens a month in the sheet.

### Tests
- 36 new Core tests (occurrences, what's scheduled, repeating tasks), 467 in total; 33 Web tests unchanged.

### Verified
- Core and Web tests; the Android, iOS (compile) and web Release builds.
- Web, in the browser, dark, pane and phone size: picking a date, a quick and a custom reminder, the time wheel, the early reminder's notification on time (with the browser's permission stubbed), opening the task from it, ticking off a daily task, the dropdowns by mouse and keyboard.
- **Not verified:** anything on real phones (`docs/test-checklists/m23-task-reminders.md`), light theme, Dutch on screen, sync of a reminder between devices.

## Milestone 22: Icons and motion (2026-12-02)

OnCue's own icon pack v2 and its animations, everywhere in the app.

### Icons
- All 148 icons are OnCue's own; the Lucide fallbacks and their notice are gone. The Plan tab has its own icon.
- Projects and routines show a drawn **mark** in their colour with one orange detail, instead of an emoji. The emoji stays what's stored, and an own emoji the pack doesn't know still shows as text. Six more choices for projects and six for routines.
- Marks take their project's colour (they were always iris).

### Motion
- **Boot splash and Welcome:** the logo builds itself; on the splash the bells keep ringing.
- **Tab bar and sidebar:** the icon plays once when you select it.
- **Ringing:** the alarm rings (instead of wiggling), a soft orange glow behind the clock, a drawn check when done. **Shake mission:** a shaking phone.
- **Sync** icons turn while syncing (Today, pull to refresh, a calendar's Sync now, Account); the logo is the loader while a calendar is being added.
- **Next up:** the countdown icon runs and pulses in the last 15 minutes, as does the now-line; the minutes slide in.
- **Toasts** draw their check. Switching on an alarm or a reminder rings its icon. Sunrise on the wake-up cards, sparkles on "day free" and "all done". The bin opens when a swipe passes the delete line and when a delete button is pressed.
- **Celebrate** when a project reaches 100 %, a sprint is closed, or the day's last task is ticked.
- Project rings fill from empty when they appear.
- Reduced motion turns all of it off.

### Tests
- 12 new tests in `OnCue.Web.Tests` (the icon list against the sprite, emoji to mark), 33 in total; 431 Core tests unchanged.

### Verified
- Core and Web tests; the Android, iOS (compile) and web Release builds.
- Web, in the browser, dark: Welcome, the Plan starters, the project editor's picker, an orange project, celebrate and "all done" on a project, an alarm switched on, the ringing screen (the bells loop and the icon no longer shakes twice), and at phone size the tab bar (plays once and ends) and the alarm cards.
- Light, at phone size: Today, a day in Calendar, the empty state and quick add, the next-up and now-line pulse before an event, and the celebration after the day's last task (in Calendar).
- **Not verified:** anything on real phones (`docs/test-checklists/m22-icons-motion.md`); the other pages in light; reduced motion; the sync loops, import loader, swipe bin and sprint celebration. The kit's `qa_endstate.py` was not run (Playwright isn't installed here).

## Milestone 21: Desktop and sprint feedback (2026-12-02)

Fixes and changes from using the web version on a desktop: pages use the screen, every event is readable and shows its tasks, and sprints are clear to close and keep their history.

### Layout on the desktop
- **Welcome** is centred and no longer scrolls.
- **Today:** the projects and routines above the tasks line up with the rest of the page and wrap instead of being cut off. (On phones the first card no longer slides to the screen edge.)
- **Calendar and project pages** use up to 1800 px.
- **Board:** each column is a clearly separate box, the columns fill the page, and the sideways scrollbar only appears with many columns. The project header is one row. Sprints use two columns, notes more per row.

### Calendar
- An event during a longer one lies on top of it and keeps three quarters of the width, instead of both getting half. Events that start within an hour of each other still sit side by side.
- Short events show their title on one line (and the time if it fits); hover or keyboard focus opens them. Hovering the long event below one leaves it readable.
- **Tasks on events:** a checklist with "1/3" on events with linked tasks, a green check when they're all done (week, day, all-day row, Today, search).
- On phones the small title on top no longer overlaps the buttons next to it (any page with several buttons).

### Sprints
- **Closing** lists the unfinished tasks, lets you choose where they go when there is a choice, and the button says what it does: "Move to backlog and close". Tasks moved to the backlog are now really in the Backlog column.
- **History:** open a finished sprint to see its goal, burndown, what was finished, and what wasn't and where it went. It stays as it was, also when tasks are renamed, reopened or deleted later. Sprints closed before this version only show the finished tasks they still have.
- **The board leaves out finished sprints.** Finished ends with "12 in finished sprints", which opens the history. "Everything" is now "Whole board".
- Reopening a task from a finished sprint puts it back on the board.

### Plan
- The task, event and routine panels close when you leave the page they were opened on.

### Less small print
- Explanations are behind an **i** that opens them in place, in the task sheet, project editor, note page, event details and editor, reminders, wake-up rules, alarms, calendars, work schedules and account.

### Tests
- 431 Core unit tests (+10): cascading and side-by-side layout, event task counts, closing to the backlog or a sprint, the closed sprint's snapshot (also after a reload), the board without finished sprints, reopening and dragging out of a closed sprint, and sprints from before history.

### Verified
- Core and end-to-end tests; the Android, iOS (compile) and web Release builds.
- Web, in the browser: no sideways scrolling on Calendar, Today, Plan and a project at 1280, 1440, 1920 and 2560 px; the Today strip's edges; the overlapping and short events (dark), with hover and keyboard; ticking an event's task; leaving a project with a task open by the sidebar, the browser's back and the page's back, and back from a note reopening its task; closing a sprint to the next sprint and to the backlog, its history, and the board afterwards; the i buttons by mouse and keyboard, in Dutch, at phone size; light theme for the board and Today.
- **Not verified:** anything on real phones (`docs/test-checklists/m21-desktop-feedback.md`), and sync of sprint history between devices.

## Milestone 20: Backlogs (2026-12-02)

Every project now has a backlog, and a project can be **Standard** (the list it always was) or **Professional**: a board with Backlog, In progress, your own columns and Finished, with priorities, story points and sprints with a burndown. Notes can be linked to tasks in both modes, and "to-do" is now **task** (Dutch: **taak**).

### Wording
- "To-do" is "task" / "taak" everywhere in the app.

### Notes linked to tasks
- In a task's sheet, **Linked notes**: link notes of the same project, or **New note**, which opens the note and brings you back to the task.
- On a note's page, **Tasks**: the linked tasks (tick them off right there) and "Link task".
- Task rows show a paperclip with the number of notes; note cards show "2 tasks". A note that's deleted or moved to another project disappears from the task by itself.

### Professional projects
- In the project editor, choose **Standard** or **Professional**. Professional turns the Tasks tab into a **Board**; switching back keeps everything for later.
- **Columns:** Backlog → In progress → your own columns (rename, reorder, add up to 6, delete; a deleted column's tasks move to the column before it) → Finished.
- **Drag cards** between lanes and up and down in a lane (mouse: just drag; phone: hold the card for a moment). On a phone you see one lane at a time and can drop a card on a lane's chip. The **→** button on a card moves it to the next lane, and the task sheet has **Status** chips.
- Ticking a task off moves it to Finished; unticking puts it back in its column.
- **Priority** (Low to Urgent, a coloured edge and a flag) and **story points** (1, 2, 3, 5, 8, 13, 21) in the task sheet. Lane headers show how many tasks and points are in them.

### Sprints
- A Professional project has a **Sprints** tab: **Plan a sprint** (name, first and last day — two weeks after the previous one by default — a goal, and the tasks from the backlog), **Start**, and **Close**, which asks whether unfinished tasks go back to the backlog or into the next planned sprint.
- The running sprint shows days left, points (or tasks) done and left, and a **burndown** against the ideal line; hover or tap a day for its numbers, or open it as a table.
- Finished sprints list their **velocity**, with the average of the last three.
- While a sprint runs, the board shows only its tasks (switch to **Everything**), and quick add puts new tasks into it. The task sheet has a **Sprint** choice.

### Plan page
- Above the list, choose **Today** or a project: a project shows its header and its list or board right on Plan, and quick add files into it.

### Sync
- One new synced collection, `sprints`; the rest are new fields on tasks and projects. The server accepts the new collection without an update, so the order of updating server and apps doesn't matter. Older app versions ignore the new fields (and an edit made there drops them).

### Tests
- 421 Core unit tests (+16): note links (same project only, deleted notes, both directions, older tasks without links), the board (lanes, moving in and out of Finished, ranks between neighbours, a deleted column reading as Backlog or handing its tasks on, totals, a carried-over task keeping its column and priority), and sprints (one running at a time, re-planning, closing to the backlog or the next sprint, burndown in points and in tasks, velocity, default dates, deleting a project with its sprints and Undo, sync collections).

### Verified
- Core and end-to-end tests; the Android, iOS (compile) and web Release builds.
- Web, in the browser (desktop and phone size, Dutch): the Taak wording; linking notes from the task and from the note, and back from the note to the task; switching a project to Professional, adding, renaming and deleting a column; dragging cards between lanes and within a lane with the mouse; dropping on a lane chip at phone size; priority, points and the lane totals; the Today / project switch on Plan for a Standard and a Professional project with quick add; planning, starting and closing a sprint (open tasks into the next one), the burndown with its readout and table, velocity, and the sprint-only board with quick add into the sprint.
- **Not verified:** dragging by touch (long press) on real phones, and sync of sprints between devices (`docs/test-checklists/m20-backlogs.md`).

## Milestone 19 addition: tags, project filter, to-dos back to their project (2026-12-02)

Projects can be grouped with tags like School and Work and filtered by tag or calendar. A to-do gets its project right when you add it, and if it isn't done when your school or work day is over it goes back to that project instead of piling up as overdue on Today.

### Tags and filter
- **Tags on projects:** in the project editor, tap School or Work (Dutch: School, Werk), a tag you already use, or type your own (Enter adds it). Tags show on the project tile and the project page.
- **Filter on Plan:** a row of chips above Projects: All, each tag, and each calendar your projects are linked to (including projects linked by a course code only). One tag and one calendar can be combined. The filter stays while the app is open, and a new project made while filtering starts with that tag or calendar.

### To-dos and their project
- **Quick add has a folder button** to pick the to-do's project (on Plan, Today and Calendar; on a project page it's that project). The pick stays for the next to-do until you clear it, so you can add several for one course in a row. Typing `#project` still works and wins.
- **Back to the project after the day:** a to-do in a project that's planned for a day and not done when that day is over leaves Today and stays in its project, marked "↩ Yesterday" (the day it was planned for). "Over" means the end of your school or work day: when the last event of the project's calendar that day ends (a night shift: the next morning), or midnight without events. It no longer counts as overdue; give it a day to plan it again. A toast tells you how many went back.
- Per project, **"Unfinished to-dos go back to the project"** can be switched off (they then stay on Today as overdue, as before). To-dos without a project stay overdue as before.
- The to-do sheet says where an unfinished to-do will go, and why it has no day after going back.

### Sync
- Tags, the switch and the "back from" day are new fields in the existing `projects` and `tasks` documents; no new collections, so no server update is needed first. Older app versions ignore the new fields (and an edit made there drops them).

### Tests
- 405 Core unit tests (+8): tags cleaned and listed by use, filtering by tag and by calendar (also for course-code links), older projects read with carry-over on and no tags, the day end of a calendar-linked and a text-linked project, midnight without events, the switch, to-dos without a project, a night shift ending the next morning, a to-do ticked off meanwhile not moved, and the service moving to-dos at start and when a shift ends.

### Verified
- Core and end-to-end tests; the Android, iOS (compile) and web Release builds.
- Web, in the browser (desktop and phone size, Dutch): tags in the editor (starter, own tag), tags on tiles and the project hero, the filter chips (Werk shows only Winkel), the quick-add folder button with its sticky project chip, the to-do sheet hint, a to-do moved to yesterday going back to its project within a second with the toast, and the "↩ Gisteren" mark in the project.
- **Not verified:** on phones (`docs/test-checklists/m19-plan-tags-carry-over.md`), with the real HR timetable and work schedule (the end-of-day timing), and across synced devices.

## Milestone 19: Plan (2026-12-02)

A new **Plan** tab for work and school: projects with their to-dos, notes and progress, general notes, and routines that come back on your workdays. It's linked to your calendar and syncs with your account.

### Projects
- A project per course, assignment or work stream: a name, an emoji, a colour and an optional **deadline** ("5 days left").
- **Progress:** a ring with the percentage done, open / done / overdue counts, and bars for what you finished on each of the last 7 days.
- **Linked to your calendar:** pick a calendar and, if you like, a course code or word the events must contain (e.g. `INFDB01`); the editor shows how many events match. The project then shows its **next class or shift**, appears under **Today → To do** on days with its events, and its to-dos can be due "Next class".
- Each project has its to-dos and its notes (a tab each). Done to-dos fold into "Done (n)", which can be cleared. Finished projects move to "Finished projects"; deleting one takes its to-dos and notes with it, with Undo.

### To-dos
- **Quick add** understands a day, a project and a star: `Hand in report friday #Databases !`. Chips show what it understood while you type (English and Dutch: vrijdag, morgen, volgende week…); × keeps the text as typed.
- Tap a to-do for its sheet: rename, star, the day (Today, Tomorrow, Next class, the next shift of a work schedule, any date), the project, and notes. **Checklist lines in the notes are its steps**, and the list shows "2/5".
- Ticking one off: the circle pops and throws sparks in the project's colour, the title strikes through, and the row folds away. Swipe left to delete, with Undo.
- Plan shows **Today** (due today and overdue, with a progress ring that turns green, with confetti, once everything is done), **This week**, and **Anytime** (no day, no project).
- **In an event's details** (a lesson, a shift) there's now a To-dos section: what you add there is due that day, linked to that event, and lands in the project the event belongs to.
- **Calendar:** each day lists its to-dos, and "To-do for this day" adds one.

### Notes
- General notes and notes in a project, as paper cards with a folded corner, tinted in a colour of your choice. Bold, lists and checklists as in event notes. Pin a note to keep it first. An empty new note isn't kept.

### Routines
- A checklist that comes back with fresh checkboxes **every day, on chosen weekdays, or on the days a calendar has events** ("Before work" on every shift of your work schedule). It shows on Plan and Today on those days; tick the items in a sheet whose bar fills segment by segment.

### Sync
- Projects, to-dos, notes, routines and their ticks sync with your account like everything else (newest change wins).
- **Update the server before the phones** (push `main`; Fly deploys it). The current server doesn't know the new data yet and would refuse it until then; nothing is lost in the meantime (it waits on the phone). From now on the server accepts new kinds of data before it knows them, and a phone that updates fetches the new kinds once from the start, so the order doesn't matter in future.

### Tests
- 397 Core unit tests (+20): what's due today and overdue, ticking off and restarting, deleting a project with Undo, progress and the 7-day bars, projects matched by course code with their next class, routines by calendar and weekday with fresh ticks per day, quick add (day words in English and Dutch, titles left alone, `#project`, `!`), and that every Plan document syncs with `updatedAt`.
- 21 end-to-end tests (+2): a project, to-dos, a note and routine ticks go from the phone to the web and a tick comes back; a phone that was linked before Plan existed fetches the Plan data made elsewhere once after updating.

### Verified
- Core and end-to-end tests; the Android (Release, 0 warnings), iOS (Release, compile; only the older `BGTaskScheduler.Submit` warning) and web (Release, 0 warnings) builds.
- Web, in the browser (phone size and desktop): first visit with starters → new project → quick add with chips (Friday, Starred, Today) → ticking (sparks, fold, ring 33 %, today's bar) → to-do sheet with steps (1/2) → Plan's Today ring and This week → a new note (title, then text, colour, project, pin) as a card in the project → a routine ticked to "All done" with confetti → Today's To do (routine and linked project with its lesson time) → a to-do added from an event's details → linking the project to a calendar with a match (count and next event shown live) → the two-column desktop layout.
- **Not verified:** on phones (`docs/test-checklists/m19-plan.md`), with your HR timetable and work schedule, Dutch, light mode, and syncing between the iPhone and the web.

## Milestone 15: Accounts and sync (2026-12-02)

Sign in, and the iPhone you already use and the web show the same calendars, events, notes, alarms and settings. Signing in never loses anything. (M13 and M14 are still to come; you asked for this one first.)

### Signing in
- **Settings → Account**, and "Already use OnCue? Sign in" on the first onboarding screen. Create an account with **email + password**, or **Continue with Google** (once you've set up Google on the server; see `docs/deploy.md`).
- **The first sign-in keeps everything.** The phone's calendars (with their links), events, notes, colours, hidden events, reminder settings, alarms, wake-up rules and work schedules go up to your account; nothing on the phone changes. A new browser that signs in gets all of it.
- **When both sides already have data**, OnCue asks: *Keep both* (recommended; nothing is deleted, and where both have the same item your account's version is kept) or *Use my account only*.
- **Sign out** keeps the data on the device, or clears it ("Sign out and clear this device", for a shared computer). **Delete account** removes everything from the server; the device keeps its data.
- Calendar links (with their private tokens) are stored **encrypted** on the server. The web stays signed in with a cookie that scripts can't read; the apps keep their tokens in the Keychain / Keystore and stay signed in for 180 days after their last sync.

### Syncing
- A change goes to the server two seconds after you make it, and the other devices pick it up when they open or resume, every two minutes while they run, and in background refresh. "Sync now" is on the Account page.
- Per item the newest change wins (an alarm edited on two devices keeps the later edit, on both). Alarms re-arm straight after a change from another device, so an alarm turned off on the web stops ringing on the phone.
- Theme and language stay per device. So do what each device has armed or scheduled.

### Server
- `OnCue.Web` now also runs the accounts and sync API, in one Docker container behind Caddy (automatic HTTPS) on your VPS: `Dockerfile`, `deploy/` (Compose, Caddyfile, `.env.example`) and **`docs/deploy.md`** (setup, Google, putting your iPhone's data in, updates, backups). SQLite database and keys on one volume; database changes apply themselves at start-up.
- Or run it on **Fly.io** instead of a VPS, straight from GitHub (dashboard → Launch an App from GitHub, Auto Deploy on every push to `main`): `fly.toml` and the Fly.io section in `docs/deploy.md`, with the exact choices for each field. HTTPS and daily volume snapshots included.
- Set `ONCUE_ALLOWED_EMAILS` so only you can create an account. Five wrong passwords lock an account for 15 minutes.
- For the iPhone build, add the repository variable `ONCUE_SERVER_URL`; without it, type the address on the sign-in screen.

### Also
- **The iPhone app icon is back.** Since M9 the iPhone build left out its icon (the catalog with the light, dark and tinted icons was skipped at build time); a phone that already had OnCue kept showing the old icon until it was reinstalled.

### Not yet
- Email verification and "forgot password" (need a mail provider), Sign in with Apple and passkeys (need a paid Apple developer account), instant push of changes (polling every two minutes for now).

### Tests
- 377 Core unit tests (+5: which writes are recorded for sync, calendar links never copied into the outbox, server changes vs local changes waiting, outbox clean-up), and the Dutch check for the 77 new strings.
- **New: 19 end-to-end tests** (`tests/OnCue.Web.Tests`): real devices (Core services) against the real server. A phone full of data signs up, then the web signs in and gets **exactly** the same documents and calendar links; changes go both ways; the newer edit wins; keep both / use my account; sign out and back in; a restart; token refresh; links encrypted in the database; error messages; the email allowlist; delete account; no bouncing of identical writes; the API header; picking up a web session after a Google round trip; the health check.

### Verified
- Core and end-to-end tests; the Android (Release, 0 warnings), iOS (Release, compile) and web (Release, 0 warnings) builds. The iOS build shows one older warning, not from this milestone: `BGTaskScheduler.Submit` is obsolete in the iOS 27 SDK (`IosIntegration.cs`).
- Web, in the browser (phone size): onboarding → alarm → Settings → Account → Create account (uploaded: checked on the server; the session cookie isn't readable by script) → Sign out and clear this device (the browser was empty) → "Already use OnCue? Sign in" → straight to Today with the alarm back.
- **Not verified:** anything on phones (`docs/test-checklists/m15-accounts-sync.md`): signing in on your iPhone, Google on iOS and Android, background sync, the Docker image on a VPS. Google sign-in was only tested up to "not set up on this server", since there's no Google client here.

## Milestone 12: Dutch (2026-12-01)

OnCue now speaks Dutch. The phone's language decides which one you get.

### Language
- **Every screen, notification and alarm is in Dutch** when your phone (or browser) is set to Dutch: all 667 texts, in informal Dutch, plus the iPhone permission prompts. Dates, weekdays and times follow too (ma, di, wo…; the week starts on Monday).
- **Settings → Appearance → Language:** Automatic (follows the device), English or Nederlands. Automatic picks Dutch on a Dutch phone and English otherwise. English on a Dutch phone keeps Dutch date and time formats.
- **The phone's per-app language works as well:** iPhone Settings → OnCue → Language, and Android 13+ Settings → Apps → OnCue → Language.
- Switching takes effect straight away. Reminders and alarms that are already set are rescheduled with the new texts, and Android's notification categories get the new names. The buttons on reminder notifications (Snooze, Got it, Open) switch at the next app start.

### Also
- The spec now lists the next milestones you asked for: 13 more missions, 14 edit one occurrence of a repeating event, 15 accounts and sync, 16 web push, 17 calendar sharing, 18 write back to Google and Outlook.

### Tests
- 372 unit tests (+19): the language choice (Automatic on Dutch, English, Flemish and German phones; English on a Dutch phone keeps the 24-hour clock; fallbacks; device language tags), and that every English string has a Dutch translation with the same placeholders.

### Verified
- Core tests; the Android (Release), iOS (Release, compile) and web (Release) builds, all with 0 warnings. The iOS build contains the Dutch resources, and the iOS build picks up the two `InfoPlist.strings` files as bundle resources.
- Web, in the browser: switching to Nederlands reloads into Dutch (navigation, settings, weekday names, Monday first, `<html lang="nl">`), and Automatic goes back to English.
- **Not verified:** on phones (`docs/test-checklists/m12-dutch.md`): the device language at first start, the per-app language settings, the iPhone permission prompts in Dutch, alarms and reminders in Dutch after a switch. The Dutch texts were checked for completeness and placeholders, not read through on every screen; tell me anything that reads oddly.

## Milestone 11: Ringing like Alarmy (2026-12-01)

Your follow-up to M10: on an iPhone, Alarmy keeps an alarm at full volume, turns it back up when you lower it, the volume buttons don't stop it, and the alarm stays on top. OnCue now works the same way.

### iPhone
- **OnCue rings alarms itself while it's open in the background**, the way Alarmy does. Leave OnCue in the background (don't swipe it away in the app switcher) and at an alarm's time OnCue plays the alarm itself instead of the system alarm:
  - **at 100 % volume**, also in silent mode; turn it down and it goes straight back up;
  - **the volume buttons can't stop it** (they only stop the system alarm, which isn't used then);
  - it keeps ringing until you stop it (or finish the mission) in OnCue. A **"Tap to stop"** notification sits on the lock screen and pops up again every 30 seconds over other apps; tapping it opens the ringing screen. iOS doesn't let any app draw over other apps, Alarmy included, so this is as far as "on top" goes on an iPhone.
- **If OnCue was closed**, alarms still ring as before: as system alarms (AlarmKit) or notifications, at the ringer volume. Swiping OnCue away with alarms set shows "OnCue was closed: open it once and leave it in the background". If you swipe it away while an alarm rings, the system alarm takes over within two minutes.
- Music, podcasts and calls work as usual while OnCue waits in the background. After a call, OnCue picks up where it was.
- The note on the Alarms page now says to leave OnCue open in the background.

### Android
- **The ringing screen comes back on top:** if you leave it (home, recents, another app) while an alarm rings, it returns within a couple of seconds, until you stop the alarm. Android needs **Display over other apps** for this, as Alarmy asks: it's a new item on the Alarms page ("A ringing alarm can't come back on top" → Fix). Without it the alarm keeps ringing and its notification opens the screen, as before.

### Costs
- **Battery:** waiting in the background with a silent audio loop uses some battery while an alarm is set (Alarmy has the same trade-off).
- **App Store:** Apple may ask about the background audio if OnCue is ever submitted; it's fine for the sideloaded build. See DECISIONS §21.

### Tests
- 353 unit tests (+1): the new "Display over other apps" permission shows on the Alarms page only when missing.

### Verified
- Core tests; the Android (Release), iOS (Release, compile) and web (Release) builds, all with 0 warnings.
- **Not verified:** everything on phones (`docs/test-checklists/m11-ringing-like-alarmy.md`). The iPhone part can only be tested on a real phone: background audio, the volume hold while locked, the takeover from AlarmKit, the closed-app notice. Whether iOS lets OnCue raise the volume while the phone is locked is the biggest open question (Alarmy and the open-source Flutter `alarm` package rely on it).

## Milestone 10: Phone feedback (2026-12-01)

Changes from testing the Milestone 8 build on an iPhone.

### Fixes
- **The time wheel no longer drags the sheet:** in New event (and every other sheet with a time wheel), scrolling the hours or minutes sometimes moved the whole sheet with it. A touch that starts on a wheel, or on any list that scrolls by itself inside a sheet, now stays with that list.
- **New alarms ring once by default.** They used to start on weekdays. Pick days to make one repeat.

### Swipe left to delete
- **Alarms:** swipe an alarm to the left to delete it. A short swipe shows a red **Delete** button; a long or quick swipe deletes straight away. **Undo** in the message puts it back.
- **Events (Today, and all-day events on the Calendar):** swipe left on one of your own events to delete it (just that day for a repeating one). Events from a subscribed calendar can't be deleted there, so the same swipe **hides** them, as "Hide event" does. Undo works for both.
- Only one row is open at a time; a tap elsewhere closes it. Delete and Hide are still on the event's details and in the alarm editor, for screen readers and keyboards.

### + menu and quick alarms
- **The + on Today and Calendar opens a menu** on a phone: **Event** (the quick New event sheet, as before), **Alarm** (a new alarm) and **Quick alarm**. On the web + still goes straight to a new event, as the web can't ring alarms.
- **Quick alarm** (like Alarmy's): tap **+1 min**, **+5 min**, **+10 min**, **+15 min**, **+30 min** or **+1 h** to add up time; it shows "In 45 min" and "Rings at 14:32", then **Set**. It rings once, to the second, with the default sound, and removes itself after it has rung (also when you turn it off, with Undo). It shows as "Quick alarm" in the alarm list and can be edited there like any alarm. Up to 24 hours ahead.

### Ringing
- **Full volume while an alarm rings (Android):** the alarm volume goes to 100 % when an alarm starts and goes back to where it was afterwards. If it's turned down while ringing, it goes straight back up.
- **Volume buttons can't stop or hide the ringing screen (Android):** while an alarm rings, the volume keys do nothing. Only Stop (or the mission) ends it.
- **iPhone, OnCue's own ringing screen** (when the app is open or you tap the alarm): the phone's volume goes to 100 % and the volume buttons can't turn it down; it goes back to your volume afterwards.
- **iPhone, the system alarm on the lock screen (AlarmKit):** apps can't change how this behaves. iOS plays it at the ringer volume, and **pressing a volume button stops it**; Apple documents this for AlarmKit and doesn't let apps turn it off. An alarm with a mission still rings again a minute later until the mission is done in OnCue.
- **New look for the ringing screen:** a ringing bell with ripples, stars that fade into the sunrise glow, the alarm's name in a pill and an icon on Stop. Still calm with "reduce motion" on.
- **iPhone system alarm:** the Snooze button text is Midnight on Cue Orange (brand rule) and Stop uses the ✕ symbol. Apple allows little more: title, button text, colours and symbols.

### Tests
- 352 unit tests (+4): a quick alarm rings after the chosen time to the second, past midnight it rings the next day, it stays while ringing or snoozed and is gone once done (also after a restart), and turning it off removes it while a normal alarm stays.

### Verified
- Core tests; the Android (Release), web (Debug and Release) and iOS (compile) builds, all with 0 warnings.
- In the web preview at phone size (with alarms temporarily switched on for the web build): the + menu (three options above the button, centred, over a dim page); the quick alarm sheet (+30 and +5 make "In 35 min" with the right ring time; Set adds a "Quick alarm" to the list with "Rings in 35 min"); swipe on an alarm (short swipe stays open on Delete, the drag doesn't open the editor, a long swipe deletes, Undo brings it back, a plain tap still opens the editor); swipe on one of your events on Today (deleted, the detail sheet didn't open, Undo restores it); a new alarm shows "Once" with no days on; dragging on the time wheel in New event no longer moves the sheet, while dragging the header still does; the restyled ringing screen renders (bell, three ripples, title pill).
- **Not verified:** everything on phones (`docs/test-checklists/m10-phone-feedback.md`): the volume hold and volume keys (Android and iPhone), the wheel fix on a real touch screen, swipe feel, and the iPhone system alarm's Snooze colours.

## Milestone 9: Polish (2026-12-01)

### Desktop web (≥ 900 px)
- **Week view:** the Calendar shows the whole week on one hour grid, with an all-day row, today's column tinted and the now-line. Click a day's header to select it. **←/→** buttons (and keys) move a week. The month view and the phone's day view are unchanged.
- **Event details in a side panel:** on the desktop, an event opens in a panel on the right instead of a centred dialog. The page stays usable next to it: click another event and the panel switches to it. On windows ≥ 1200 px wide the page makes room for the panel; narrower ones overlay it. **Esc** closes it and focus goes back to the event you came from.
- **Keyboard shortcuts:** **T** today, **N** new event, **←/→** previous/next day, week or month on the Calendar, **/** search, **?** the list of shortcuts (also under **Keyboard shortcuts** at the bottom of the sidebar), **Esc** closes. They're ignored while you type in a field or while a dialog such as New event is open.
- **Today in two columns:** the day on the left; tomorrow's first event, wake-up alarms and the sync status on the right. It falls back to one column when the side panel makes the page narrow.
- Today and Calendar use more of the window's width (up to 1180 px instead of 760 px).

### Motion
- Changing the day (phone) or week (desktop) slides the new one in from the side it's on.
- Search results fade up as they appear, like Today's schedule and the alarm list. Everything still respects "reduce motion".

### Errors and empty states
- **A page that fails no longer breaks the app:** it shows "This page ran into a problem" with **Try again** and **Go to Today**, and moving to another page starts fresh. Before, an unexpected error left only the red bar at the bottom.
- Existing empty states (Today, Calendar, calendars, search, alarms, wake-up rules, not-found pages) were checked; nothing was missing.

### Accessibility
- **Contrast** checked for the text and background pairs the app uses, in both themes (WCAG AA, 4.5:1). Two failed and are fixed:
  - orange text on sheets in dark mode (4.3:1): it is a little lighter in dark mode (4.9:1);
  - the red error bar (3.6:1): Midnight text instead of Paper (4.6:1).
- **Dialogs keep the keyboard inside:** Tab and Shift+Tab cycle within an open sheet. When a sheet closes, focus returns to what opened it.

### Performance
- **Faster date queries:** events are kept sorted by start time, so Today, the calendar and wake-up planning look up a few days instead of scanning every event (a timetable has thousands).
- **Search shows 50 results at a time** with "Show 50 more". A one-letter search used to render every match at once, which stalls a phone.

### App icons
- **iPhone:** the brand kit's dark and tinted icons are now used (iOS 18+ home-screen styles), from a hand-made asset catalog (`Platforms/iOS/Resources/Assets.xcassets`). MAUI's icon generator can't make those variants.
- **Android themed icon:** already in place. MAUI generates the monochrome layer from the icon's foreground, which is the same silhouette as the kit's `ic_launcher_monochrome`, so no change was needed.

### Tests
- 348 unit tests (+4): date queries through the new index return exactly what a full scan returns (400 random events including all-day, multi-day and three-week events, over 75 days and 1- and 7-day windows), and the index follows added and deleted events.

### Verified
- Core tests; the Android (Release), web (Debug and Release) and iOS (compile) builds, all with 0 warnings.
- The iPhone icon catalog builds on a Mac: the iOS sideload build of this commit passed in CI (run 46724104961), and the simulator smoke test launched it (run 46724104960). Whether the dark and tinted icons show on a home screen is on the checklist.
- In the web preview at 1400 × 900:
  - Today's two columns;
  - the week view (7 days, events in the right columns, sticky header);
  - the side panel: opens on the right, the page makes room, another event swaps in, **←/→** and **T** still work with it open, **Esc** closes it and focus returns to the event;
  - **?**, **N** (a modal: **T** is ignored while it's open, Tab and Shift+Tab wrap) and **/** (search, with the field focused).
- At phone size: the day view slides, and an event opens as the bottom sheet (modal, with scrim). The layout switches live when the window is resized. No console errors.
- **Not verified:**
  - "Show more" in search (the test data has only 5 events);
  - the error card (it needs a page that throws);
  - everything on phones (`docs/test-checklists/m9-polish.md`).

## Milestone 8: Work schedule calendar (2026-12-01)

### Work schedule
- **Settings → Calendars → Add calendar → Work schedule** (new): a calendar for a job with the same hours every week.
  - Name (default "Work") and an optional place.
  - Working days (Mon–Fri to start, with Weekdays / Every day shortcuts).
  - **Hours per day:** tap a day to set From and Until. An end time before the start time is a night shift that ends the next morning ("22:00–06:00 (next day)"). **Use these hours for every working day** copies one day's hours to the rest, and a day you add takes the hours you set last.
  - **Wake-up alarms per day:** a switch for each working day. Turn it off and wake-up rules don't ring for that shift, for example a late shift.
- Shifts show up everywhere like other events: Today, the calendar, search, reminders (the calendar's default reminders) and wake-up rules. Notes, colour, hide and "Don't wake me for this" work per shift.
- **Day off:** open a shift and tap **Day off** (with Undo) to remove just that date. Upcoming days off are listed in the schedule editor, each with **Undo**.
- **Editing:** the calendar's page has **Days and times** (the editor, with a summary such as "Mon, Tue, Fri · 09:00–17:00") and **Export to .ics** (one weekly event per working day). A shift's edit button opens the editor. Renaming the calendar renames its shifts. Notes stay on their shift when its hours change.
- The calendar list shows "Work schedule · Mon, Tue, Fri · 09:00–17:00".

### How it's built
- Core: `WorkSchedule` (days with start/end, place, zone, start date, days off) and `WorkScheduleService`. Each working day becomes a weekly series in the **manual-event pipeline** (iCalendar → importer → `SyncDiff`), so recurrence, DST, overlays and export are the tested code paths.
- Each calendar is its own source (`SourceKind.WorkSchedule`); the schedule is stored in a new `schedules` collection and removed with the calendar.
- **"May wake me" is the day's series setting** ("Don't wake me for this series"). The editor and the shift's sheet show the same switch, and wake-up rules needed no changes.
- Schedules are regenerated on app start, like your own events, so a year ahead is always there.

### Tests
- 344 unit tests (+7):
  - shifts repeat weekly from the day the schedule was made, keep their wall-clock time across DST, and carry title and place;
  - a night shift ends the next morning;
  - changing the hours keeps notes, and removing a day removes its shifts;
  - a day off can be undone;
  - "may wake me" is stored per day;
  - a schedule is stored, renamed, exported and deleted with its calendar;
  - wake-up rules ring for a shift and skip a day with wake-up off.

### Verified
- Core tests; the Android, web and iOS (compile) builds.
- In the web preview (phone size): created a schedule with a name, a place, six days, a night shift and Friday's wake-up off. Then checked the calendar page and list status, the shift's sheet (edit button, hint, **Day off** with toast), the days-off list with Undo, the wake-up rules' coming days (Friday skips the shift and uses the next event) and deleting the calendar. No console errors.
- **Not verified yet:** on phones; see `docs/test-checklists/m8-work-schedule.md`.

## Milestone 7: AlarmKit (2026-12-01)

### Real alarms on iPhone (iOS 26+)
- On iOS 26 and later, OnCue alarms (your own and wake-up rules) are now **system alarms through AlarmKit**: they ring in silent mode and Focus and show Apple's alarm screen on the lock screen, tinted Cue Orange, with **Stop** and, for alarms without a mission, **Snooze**.
- **Missions are still enforced:** an alarm with a mission rings again every **2 minutes** (10 times) after Stop, titled "… · finish your mission in OnCue", until you finish the mission in the app. Opening OnCue during that time goes straight to the mission, and finishing it cancels the rest. In a wake-up series the follow-ups stop where the next alarm begins.
- **With OnCue open,** a system alarm becomes OnCue's own ringing screen (mission, ducking, snooze limit) and the system alert is silenced.
- **Permission:** asked once, when you save your first alarm or wake-up rule. If it's not given, the Alarms page shows "Let your alarms ring like real alarms" with **Fix** (asks, or opens OnCue in Settings). Until then, and on iOS 17–25, alarms work as before (notification chains), and the Alarms page says which of the two is in use.

### How it's built
- **`src/OnCue.AlarmKit`:** one Swift file with a C interface (`OnCueAlarmKit.swift`) and `build.sh`, which compiles it with `swiftc` into `OnCueAlarmKit.xcframework` (iPhone + simulator). There's no Xcode project and no binding project. AlarmKit is weak-linked, so older iOS versions still start.
- Both iOS workflows build the framework before the app. The `.ipa` job fails if the framework or `NSAlarmKitUsageDescription` is missing from the app.
- The C# side is `Platforms/iOS/IosAlarmKit.cs` (P/Invoke + unmanaged callbacks). `IosAlarmScheduler` picks system alarms or notification chains per re-arm.
- Core:
  - `IAlarmScheduler.Style` (`Single` / `NotificationChain` / `SystemAlarms`) replaces `UsesNotificationChains`.
  - `AlarmPlanner` plans follow-ups and the system-alarm list. Ids are stable hashes, so a re-arm only touches what changed.
  - `RingWindow` decides when an unanswered ring still counts as ringing.
- Cue Orange for the alarm tint comes from `brand.css` at build time (`BrandAccent`).

### Fixes found while building
- A one-off alarm the app picked up mid-chain (iOS, app opened while it was going) stayed on and would have rung again the next day after its mission. It now turns off like any one-off that rang.

### Tests
- 337 unit tests (+4): follow-ups only for mission alarms and trimmed to the next ring; the 48-alarm budget; the system-alarm list (stable ids, new id on change, follow-up titles, snooze only without a mission, past times left out); the service end to end (no notification slots reserved, a mission still due after Stop, the ring's follow-ups moved after opening the app, completion clears them, a plain alarm answered on the lock screen shows nothing and turns off).

### Verified
- Core tests; the Android, web and iOS (compile) builds; the iOS build compiles the AlarmKit interop code.
- **Not verified yet:** the Swift bridge itself has only been written, not compiled; it compiles in CI on the next push (the two iOS workflows). Nothing has run on an iPhone: see `docs/test-checklists/m7-alarmkit.md`.
- **Update:** the first CI run on this commit (5cca226) compiled the Swift bridge on the first try. The iOS sideload build is green, with the framework and `NSAlarmKitUsageDescription` in the `.ipa`.
- **Update:** the iOS simulator smoke test (iPhone 17, iOS 27.2, Debug, run 46720283376) launches the app, which stays up and shows onboarding. The console logs `OnCue AlarmKit: NotDetermined`, so the bridge loads and AlarmKit answers before permission is asked. (The test first had to be fixed to find the simulator: commit 83ca203.)

## Milestone 6: Wake-up rules (2026-12-01)

### Wake-up rules
- **Settings → Wake-up rules** (was "Soon"): the next wake-up ("Tomorrow · 8:00 – 8:10 for Web App. Development at 9:00"), your rules, the **coming days** one by one (each can be switched off), and settings for all rules:
  - **Never before** (default 05:30): an earlier series moves later and keeps its spacing;
  - **Vacation mode**, with an optional last day;
  - **Never wake me for**: words in a title that never count (case and accents ignored).
- **Rule editor:**
  - days; first alarm 5 min – 4 h before; 1–10 alarms, 1–30 min apart;
  - optional different lead time for **online** events;
  - which **calendars** count (default: all, including ones added later);
  - mission, with **only on the last alarm** (default); sound; snooze (off by default); name; on/off; delete.
  - A live **"With your calendar"** preview shows the next three days with your real events.
- **What counts as the first event:** timed, not cancelled or hidden, in a chosen calendar, not marked "Don't wake me for this" (event or series), no ignored word in the title, and not an HR "n.v.t." placeholder.
- Alarms are generated for **today plus 7 days** and regenerated after every sync, edit or rule change, on app open and resume, every 15 minutes, in background refresh (Android job, iOS refresh task), and after a time-zone change on Android. **Never duplicated:** each slot has a stable id and is updated in place.
- **Timetable changes:** when a sync moves or cancels the first event of today or tomorrow, the alarms move, and a **quiet notification** says so ("Tomorrow now starts at 11:00 · Software construction · alarms moved to 10:00 – 10:10", or "No wake-up alarm tomorrow"). Tapping it opens the event. Your own edits don't trigger it, and nothing moves once the morning's first alarm has rung.
- Finishing a **mission** on a wake-up alarm turns off the rest of that morning; stopping an alarm that has no mission doesn't.

### Alarms page, editor, Today
- **Alarms page:** a **Wake-up** section with a card per day (event, time pills, mission icon on the last one, a switch to skip the day with Undo) above **Your alarms**. Without rules, a card invites you to set one up.
- **Wake-up alarm editor:** shows where the alarm comes from ("Alarm 2 of 3 before Web App. Development at 9:00"), has an on/off switch for just this alarm, no repeat or delete, **Reset to the rule**, and a link to the rule. Changes you make are kept when the alarms are regenerated; a moved time stays moved by the same number of minutes if the event moves. Edited alarms get a dot on their pill.
- **Today:** the Tomorrow card shows the event the alarms are for and the alarm times, with **Skip** (and Undo). Without rules it links to the setup.
- The alarm editor's mission, sound, snooze and day pickers are now shared components (`Components/Alarms`), also used by the rule editor.

### iPhone
- A week of wake-up series is far more than the 40 alarm notification slots. Each ring's chain now stops where the next ring begins (the series takes over), and rings are armed nearest first until the budget is full. Later ones are armed on the next open, resume or background refresh, which now also regenerates and re-arms.
- Opening the app halfway through an unanswered series shows the **latest** alarm (the one that may carry the mission), not the first.

### Roadmap
- Added at your request (spec §11, DECISIONS §16): **M7 AlarmKit** (iPhone alarms that behave like the Clock app) and **M8 work schedule calendar** (a manual calendar with times per day and a per-day "may wake me" switch). Polish moves to **M9**.

### Fixes found while building
- Page-scoped `::deep` styles never applied on the Alarms page and in the alarm editor (no page-rendered element above the cards). The alarm editor's time card is now centred as intended, and the permission warnings get their styling.

### Tests
- 333 unit tests (+34): planning (first event, 8-day window, every exclusion incl. "n.v.t." and keywords, calendar filter, online lead, earliest-time shift and drop, skip and vacation, DST weekend, stable slot ids), reconciling (dated alarms with the mission on the last, idempotency, moved and cancelled first event with notices, no notice without a sync or for a skipped day, user edits surviving a moved event, frozen morning, only future slots, clean-up, ringing/snoozed never deleted, no two rules at the same minute, edits keep an alarm dated), iOS chain trimming within the budget, and the service end to end (generate and arm, restart, sync notice text, "Don't wake me" on event and series, hidden and HR placeholder, mission silences the rest, no-mission keeps the series, edits kept and reset, skip and delete, iOS mid-series ring).

### Verified
- **Web (preview browser):** imported a test week; the rule editor preview matched the calendar (8:00/8:05/8:10 for a 9:00 class; online event with its own lead time); saving generated the alarms on the Alarms page and the Coming days list; an ignore word moved Friday to the next event; Today's Tomorrow card showed the times; Skip and Undo worked; editing a wake-up alarm's sound marked it as edited. No console errors.
- **Not verified:** ringing on real phones, the move/cancel notification after a real feed change, overnight background refresh, iPhone budget behaviour.

## Milestone 5: Alarms (2026-12-01)

### Alarms
- **Alarms page:** large time cards with a toggle, repeat days, mission chip and "Rings in 7 h 32 min". Warnings with a **Fix** button when notifications, exact alarms, full-screen notifications or battery optimisation would stop an alarm (Android).
- **Editor:**
  - time wheel; day circles plus Weekdays / Every day; label;
  - mission (None / Math / Shake / Steps) with difficulty or count;
  - four bundled sounds with previews; gradually louder; vibrate;
  - snooze (5/10/15 min, at most 1/3/5 times or unlimited); **Skip next**; delete;
  - **Test alarm** rings right away with what's on screen, without saving.
- One-off alarms turn off after ringing; repeating alarms arm the next day. Wall-clock times follow the phone's zone and DST.
- **Ringing screen:** always dark, with a Cue Orange sunrise glow, a huge clock, Snooze ("N snoozes left") and Stop / Start mission. Back can't leave it.
- **Missions:**
  - **Math** (easy/medium/hard, 1–10 problems, custom number pad; a wrong answer buzzes, shakes and gives a new problem);
  - **Shake** (progress ring, tuned detector with debounce);
  - **Steps** (step detector / pedometer). Steps falls back to Math with the reason when the sensor or permission is missing.
  - The sound ducks while you work on a mission and returns to full after 20 s without interaction. A celebration ends it.

### Android
- `AlarmManager.setAlarmClock` → receiver → foreground service (`systemExempted | mediaPlayback`) playing with **alarm audio attributes**, vibration, wake lock and a full-screen notification that opens the ringing screen over the lock screen. Leaving the screen doesn't stop it; Snooze works from the notification.
- Alarms are re-armed after reboot, time or zone changes and app updates.
- Permissions: full-screen intent, foreground service, wake lock, vibrate, battery-optimisation request, physical activity (Steps).

### iPhone
- No AlarmKit yet (not in the .NET iOS SDK; wrapping it needs a Mac). Instead, each ring is a **chain of notifications one minute apart** with the alarm sound, until the mission is done in the app. The app then rings in-app (also in silent mode and in the background) and cancels the rest of the chain.
- Chains are sized to fit 40 of iOS's 64 notifications, and reminders automatically get the rest.
- The Alarms page explains the limits (silent switch and Focus).

### Sideloading onto an iPhone
- New GitHub Action **iOS simulator smoke test** (`.github/workflows/ios-simulator-smoke.yml`): builds Debug and Release for the simulator, launches the app on an iPhone 17 (iOS 27.2), fails if it isn't running 45 s later, and uploads console output, the system log, crash reports and a screenshot.
- New GitHub Action **iOS sideload build** (`.github/workflows/ios-sideload.yml`): builds an **unsigned Release `.ipa`** on GitHub's Xcode 27 runner on every push that touches `src/` (or on demand), uploads it as an artifact, and attaches it to releases for `v*` tags. How to install it with AltStore or Sideloadly: `docs/ios-sideload.md`.

### Web
- Alarms can be set up, edited and tested in the browser; the test plays in the page. Ringing with the tab closed is mobile-only, and the page says so.

### Other changes
- **Tab bar:** the active pill now wraps the icon and its label.
- Four original alarm sounds, generated by `tools/gen-alarm-sounds.py`.

### Fixes found while building
- **iOS: the app crashed at launch on every iPhone** (reported on a real device). Start-up code from M1 asked MAUI for the current view controller while the first window was still being created, and that call throws. Windows are now found through the connected scenes. iOS had only ever been compiled before; the new simulator smoke test reproduced it and confirms the fix.
- **iOS: the app would have crashed at launch on iOS 27.** Apps built with the iOS 27 SDK must use the UIKit scene lifecycle. The GitHub Action's Mac build caught it; a scene manifest and delegate were added, and URL opening and background scheduling now also follow the scene callbacks.
- The macOS runner picked .NET 11; `global.json` now pins the .NET 10 SDK.
- A 12-hour locale made the ringing clock overflow ("10:28AM" at full size): AM/PM is now drawn small.
- Status-bar icons were dark on the dark ringing screen.
- The ringing screen navigated away before the celebration (its own "alarm done" event).

### Tests
- 299 unit tests (+30): next ring (one-off, repeating, skip, not-before, DST gap and overlap), repeat patterns, ring planning and iOS chain budget, volume ramp, notification ids, math generators (every answer checked), shake detector (stillness, long peak, debounce, walking), mission fallback, and the alarm service end to end (arm, restart, one-off off after ringing, snooze limits and reset, iOS chain kept until the mission and reminder slots reserved, missed one-off, re-enable, skip next, test alarm, delete).

### Verified
- **Android emulator (API 36, Release):**
  - alarm created in the app 3 min ahead → exact alarm-clock registered;
  - app process killed and screen off → at the minute the screen turned on with the ringing screen over the lock screen, **displayed 1.38 s after the alarm**, with the alarm sound playing (`USAGE_ALARM`, foreground service type systemExempted);
  - Math mission solved → sound, service and notification gone, tomorrow armed;
  - Snooze → sound stopped, ring armed 5 min later;
  - reboot → both rings re-armed without opening the app.
  - Also found: without notification permission the sound still rings but there is no ringing screen. The Alarms page warns about this, and saving an alarm now asks for the permission.
- **Web:** editor, Test alarm, ringing screen, a wrong answer, three right answers → celebration; alarm card and toast.
- **GitHub Action:** the iOS sideload build ran green on the `xcode-27` runner (11.5 min). The artifact is an unsigned 23 MB `.ipa` with the scene manifest, the four sounds at the bundle root, the `fetch` + `audio` background modes and the motion usage text. It hasn't been installed on an iPhone yet.
- **Not verified:** real phones (volume, DND, vibration, Doze over hours, OEM battery savers), the Shake and Steps missions with real sensors, anything on an iPhone (the GitHub Action builds the `.ipa`; installing and running it needs your phone).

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
