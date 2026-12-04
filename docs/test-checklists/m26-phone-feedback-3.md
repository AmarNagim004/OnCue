# M26 Phone feedback, round 3: checklist

Install the iOS sideload build of the `m26-phone-feedback-3` branch (Actions → iOS sideload build → Run workflow on the branch). No server update needed. Before installing, look at the workflow's log:
- "Build the AlarmKit bridge": does it end with `intent: … OpenOnCueIntent` lines, or with a warning about the App Intents metadata?
- "Package .ipa": "OpenOnCueIntent registered", or the warning that Stop won't open OnCue in this build.

After installing, Settings → About shows **Last alarm** once an alarm has rung.

## 1. Alarms through the speaker

### iPhone
- [ ] Nothing connected, OnCue in front: a test alarm rings through the speaker. Last alarm: "… · Speaker".
- [ ] **AirPods in your ears**, OnCue in front: the ring comes from the phone's speaker, not the AirPods. Last alarm: "… · AirPods … → Speaker".
- [ ] The same with **wired headphones** (or a USB-C/Lightning adapter).
- [ ] The same with the alarm ringing **in the background** (OnCue open, then the home screen) and **locked**.
- [ ] Connect or disconnect the AirPods **while it rings**: it stays on (or goes back to) the speaker within a few seconds.
- [ ] Music or a podcast playing before the alarm: it pauses for the ring and can be resumed after.
- [ ] **A sleep tracker or another app that records** (the case from 4 Dec), running before the alarm: the ring is loud through the bottom speaker, not quiet in the ear speaker.
- [ ] During a phone call: the alarm plays in the call (as Apple's Clock does); Last alarm shows what iOS gave.
- [ ] With AirPods connected, the first ring: does iOS ask for the **microphone**, or show the **orange dot**? (Write down which. Saying no must not change the sound.)
- [ ] The system alarm (lock screen alert, AlarmKit) while OnCue's own sound plays: does one pause the other? (M25 question 5g.) If OnCue's sound pauses, does it come back when the alert is stopped?
- [ ] OnCue closed (swiped away), an alarm rings as a system alarm only: Last alarm says **System alarm only** when OnCue saw it, or shows the earlier ring.
- [ ] The sound preview in the alarm editor still plays through the headphones when they're connected.

### Android
- [ ] Bluetooth earbuds or a speaker connected: the alarm rings on the phone's speaker (some phones also play it on the headset). Last alarm: "… · Speaker".
- [ ] Wired headphones: the same.
- [ ] Connect or disconnect them while it rings: it stays on the speaker; Last alarm adds the change.

## 2. OnCue in front when an alarm rings

### Android (checked on the emulator, API 36, 4 Dec)
- [x] Home screen → the ringing screen comes up at the ring's start.
- [x] OnCue on another page (Settings) → the ringing screen.
- [x] Another app in front (system Settings) → the ringing screen.
- [x] Screen off → the screen wakes and the ringing screen shows over the lock screen.
- [x] OnCue swiped away from recents (process gone) → the ringing screen.
- [x] After a restart → it rings on time and the ringing screen comes up.
- [ ] On your phone: the same with a PIN or fingerprint lock, and with Samsung's or Xiaomi's battery settings.

### iPhone (only with the intent registered, see the top)
- [ ] A **mission** alarm rings with OnCue closed or in the background, phone **locked**: the alert has **Stop** and **Open OnCue**.
- [ ] **Stop** asks for Face ID and opens OnCue on the ringing screen with the mission. Note whether the alert really stopped.
- [ ] If Stop doesn't open OnCue: **Open OnCue** does.
- [ ] The same with OnCue not running at all (swiped away, or after a restart): OnCue starts on the mission.
- [ ] Phone unlocked, another app in front: the banner or Dynamic Island's Stop opens OnCue.
- [ ] An alarm **without** a mission still has Stop and **Snooze**, and Stop doesn't open OnCue.
- [ ] Without the intent (the build warned): alarms ring as before (follow-ups, own sound, "Tap to stop" every 30 s).

## 3. The project ring
- [x] Web at phone size: a project's ring grows from the old percentage to the new one when you tick a task (0 → 50 → 100 %); no burst icon at 100 %; opening the project doesn't fill it from empty.
- [x] The small rings on the Plan tiles still fill from empty when they appear.
- [ ] iPhone and Android: ticking the last task still gives the success haptic.

## 4. iPhone widgets
- [ ] Settings → About → **Widgets**: tap the **i**. Note the groups it lists for OnCue and for the widgets, the group OnCue writes to, and whether it says the widgets have it.
- [ ] The widget's text instead of the data: "Widgets have no App Group" (the installer signed the widgets without one), "Not the same App Group as OnCue", "Can't reach OnCue's data", or "Open OnCue once".
- [ ] With **Sideloadly**: which of these do you see?
- [ ] With **AltStore** (or SideStore), the same .ipa: do the widgets fill?
- [ ] Remove a widget and add it again after OnCue has been opened once.
