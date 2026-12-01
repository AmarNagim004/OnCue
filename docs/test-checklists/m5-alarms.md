# Milestone 5: device test checklist (alarms)

Alarms must be tested on **real phones**. Set a test alarm 2–3 minutes ahead (Alarms → + → time wheel) or use
**Test alarm** in the editor. Android build:

```powershell
dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release
```

iPhone: install the unsigned `.ipa` from GitHub Actions (see `docs/ios-sideload.md`).

## Setting alarms
- [ ] Alarms → + opens the editor at 07:00 on weekdays. The time wheel, day circles, "Weekdays"/"Every day", label, mission, sound, gradually louder, vibrate and snooze all work. "Rings in …" updates as you change things.
- [ ] Sound rows play a preview; tapping another stops the first. Leaving the editor stops the preview.
- [ ] Save → toast "Alarm set for … from now"; the card shows the time, repeat, mission chip and "Rings in …".
- [ ] The first save asks for notifications if you never answered that question.
- [ ] Toggle an alarm off/on from the card. A one-off alarm turned on after its time rings tomorrow.
- [ ] Edit → **Skip next** on a repeating alarm: the card says "skips <date>", and it rings the time after.
- [ ] Delete (tap twice) removes it.

## Ringing (Android)
- [ ] With the app **swiped away** and the **screen off/locked**, the alarm turns the screen on and shows the ringing screen over the lock screen within ~2 seconds, with sound and vibration.
- [ ] The sound uses the **alarm volume** and plays with the phone on silent / in Do Not Disturb (alarms allowed).
- [ ] **Gradually louder**: starts soft, full volume after ~30 s. Off: full volume straight away.
- [ ] Press Home or open another app: the sound keeps going; the ongoing "Alarm" notification brings the ringing screen back.
- [ ] **Back** does nothing on the ringing screen.
- [ ] While unlocked and using another app, the alarm shows a heads-up with **Snooze**; Snooze there works too.
- [ ] Settings → Apps → OnCue → Notifications shows an **Alarms** category.
- [ ] Alarms page shows warnings (with **Fix**) when notifications, "Alarms & reminders", full-screen notifications or battery optimisation would get in the way; Fix opens the right screen.
- [ ] Reboot the phone: the next alarm still rings (no need to open the app). Changing the time zone keeps the wall-clock time.

## Ringing (iPhone)
- [ ] The alarm arrives as a notification with the alarm sound, and again **every minute** while you don't finish the mission (the Alarms page explains this).
- [ ] Tapping it opens the ringing screen; the sound plays in the app (also in silent mode) and keeps playing if you leave the app.
- [ ] After the mission no more follow-up notifications arrive.
- [ ] Known limit: the ring/silent switch and Focus can silence the notifications (no AlarmKit yet).

## Snooze
- [ ] **Snooze 5 min** stops the sound; it rings again 5 minutes later. "N snoozes left" counts down; at the limit the button is gone.
- [ ] Snooze off in the editor: no Snooze button.

## Missions
- [ ] **None**: Stop stops it immediately.
- [ ] **Math**: Stop opens the number pad. A wrong answer buzzes, shakes the card and gives a new problem; the count only goes up on right answers. Easy/Medium/Hard feel different.
- [ ] While typing, the alarm gets quieter, and comes back to full volume ~20 s after you stop touching it.
- [ ] **Shake**: the ring fills as you shake firmly; walking around or a single jolt doesn't count many shakes. 30 shakes finishes it.
- [ ] **Steps**: choosing it asks for physical activity (Android) / motion (iPhone). Walking fills the ring. If you refuse, or the phone has no step sensor, the ringing screen falls back to Math and says why.
- [ ] After the mission: green check, "Good morning", little confetti; **Go to Today** leaves. A one-off alarm is now off; a repeating one shows its next time.
- [ ] Reduced motion (system setting): no glow animation or confetti; everything still works.

## Reminders still work
- [ ] With several alarms on an iPhone, reminders still arrive (alarms reserve their notification slots first; see Settings → Reminders for the window).
