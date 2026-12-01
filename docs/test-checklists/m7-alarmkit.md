# Milestone 7: device test checklist (AlarmKit, iPhone)

Needs an **iPhone on iOS 26 or later**. Install the unsigned `.ipa` from the **iOS sideload build** workflow (see
`docs/ios-sideload.md`). First check that the workflow run is green: it now also builds the Swift AlarmKit bridge,
and it fails if the bridge is missing from the app.

Tip: set a one-off alarm 2–3 minutes ahead to test; lock the phone and put it in silent mode.

## Install and permission
- [ ] The app installs with a free Apple ID (Sideloadly/AltStore) and starts. (AlarmKit needs no entitlement; if signing or the first alarm fails, note the error.)
- [ ] Save the first alarm: iOS asks "Allow OnCue to schedule alarms" with our text ("…ring in silent mode and Focus…"). No notification prompt comes with it.
- [ ] After **Allow**: the Alarms page note says alarms ring like the Clock app (not "arrive as notifications").
- [ ] Refuse instead (reinstall to get the question again): the Alarms page shows **Let your alarms ring like real alarms** with **Fix**, which opens OnCue in Settings. Alarms still arrive as notifications in the meantime (if notifications are allowed).
- [ ] Turn alarms on for OnCue in Settings and return: the warning is gone and the next alarm is a system alarm (check that only **one** thing rings, not a notification as well).

## Ringing (phone locked, silent mode on)
- [ ] Without a mission: it rings **through silent mode**, with the alarm screen on the lock screen: the title (label, or "Web App. Development at 9:00" for wake-up alarms), an orange tint, **Stop** and **Snooze**.
- [ ] Snooze rings again after the alarm's snooze length. Note how the snoozed state looks (there's no Live Activity widget yet).
- [ ] Stop on an alarm without a mission: done. Opening OnCue afterwards shows no ringing screen, and a one-off alarm is now off.
- [ ] With a Focus mode on (e.g. Sleep): it still rings.
- [ ] The sound is ours (Sunrise/Classic/…), not the default tone. Note whether it keeps ringing past 24 s (it should loop).

## Missions
- [ ] Alarm with a Math mission: lock screen shows **Stop** only (no Snooze). Tap Stop: 2 minutes later it rings again, titled "… · finish your mission in OnCue".
- [ ] Open OnCue (any time in those 20 minutes): the ringing screen with the mission appears, playing our sound; any system alert stops.
- [ ] Finish the mission: the sound stops and **no** follow-up rings afterwards.
- [ ] Leave the app mid-mission (home screen): about 2 minutes later the system alarm rings again.
- [ ] While the mission is on screen, a follow-up that fires is silenced immediately (no second sound on top).
- [ ] Snooze from OnCue's ringing screen (mission alarm with snooze allowed): it rings again after the snooze length, and the "at most N" limit holds.
- [ ] Leave a mission alarm ringing untouched for 5 minutes: note whether follow-ups stack (several alerts) or replace each other.

## App open
- [ ] An alarm going off while OnCue is in front: OnCue's ringing screen opens straight away (no system banner left ringing).
- [ ] **Test alarm** in the editor still rings in-app as before.

## Wake-up rules
- [ ] A rule with 3 alarms and the mission on the last: the first two have Stop/Snooze (if snooze is on) and no follow-ups; the last one gets follow-ups until the mission is done; finishing it leaves the rest of the morning quiet.
- [ ] A week of rules: Alarms page times match what iOS rings. Changing a rule moves the system alarms (old times don't ring).
- [ ] Skip tomorrow on Today: tomorrow's system alarms are gone.

## Older iPhones
- [ ] On iOS 17–25 (if you have one): the app starts (AlarmKit is weak-linked), no AlarmKit question, alarms work as notification chains (M5 checklist).

## Report back
- Screenshots of the lock-screen alarm and the snoozed state, and anything from the list above that behaved differently.
