# M28 Wake-up check: checklist

Install the builds of the `m28-wake-up-check` branch (iOS: Actions → iOS sideload build → Run workflow on the branch; Android: `dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release`). The server doesn't change.

Use **3 minutes** for the check while testing. "Rings again" means 2 minutes after "Are you awake?" appears.

## 1. Setting it
- [ ] Alarm editor: **Wake-up check** under Snooze, off by default. The i explains it, including "always stopped in OnCue".
- [ ] Turning it on picks **5 min**; 3 / 10 / 15 can be picked. Save, reopen: kept. Turn off, save: off.
- [ ] Automatic alarms → a rule: the same section. Its i also says only the last alarm (and alarms with a mission) asks. With 3 alarms and "mission on the last only", only the last generated alarm shows the check in its editor.
- [ ] Change the check on one generated alarm, then change the rule: that alarm keeps your own setting.
- [ ] In Dutch: "Wekcontrole", "Controleer of ik op ben", "Vraag na".

## 2. Answering in OnCue
- [ ] An alarm 1 minute ahead, check 3 min, no mission. It rings → **Stop**. The done screen shows **"Wake-up check at hh:mm"**.
- [ ] Stay in OnCue: at that time the **"Are you awake?"** sheet comes up with a countdown ("Rings again in 1:59"). It can't be swiped away.
- [ ] The same while the ringing screen still shows **"Alarm stopped"**: the sheet comes up over it.
- [ ] **I'm awake** → the sheet closes, "You're up. Have a good day!", and nothing rings 2 minutes later.

## 3. Answering from the notification
### Android
- [ ] Stop the alarm, lock the phone. At the check time a heads-up / lock-screen notification **"Are you awake?"** with **I'm awake** appears, with a sound.
- [ ] **I'm awake** on the lock screen (without unlocking): the notification goes, nothing rings later.
- [ ] Again, but tap the notification itself: OnCue opens with the sheet; answer there.
- [ ] Settings → Apps → OnCue → Notifications: a channel **Wake-up checks**.
### iPhone
- [ ] Stop the alarm in OnCue, lock the phone. At the check time a notification **"Are you awake?"** (time-sensitive).
- [ ] Long-press / swipe it → **I'm awake**: answered without opening OnCue; nothing rings later.
- [ ] With OnCue in front, no banner: the sheet asks.

## 4. Not answering
- [ ] Let the question run out (both phones, phone locked and OnCue in the background): **2 minutes later the alarm rings again**, same sound, same mission, full screen. The ringing screen says **"Missed wake-up check"**. The notification disappears by itself.
- [ ] Leave OnCue on the **"Alarm stopped"** screen and don't answer: when the alarm rings again, that screen turns back into the ringing screen by itself.
- [ ] Stop it: the done screen shows a new check time; answer it this time, and it's over.
- [ ] The same with OnCue **swiped away / closed**: the question still comes and the alarm still rings again (Android: through the alarm service; iPhone 26: as a system alarm; older iPhones: the notification chain).
- [ ] A **one-off** alarm (it turns itself off when it rings) still rings again after a missed check, and stays off afterwards.
- [ ] A **quick alarm** with a check stays in the list until the check is answered, then disappears as before.

## 5. What doesn't ask
- [ ] **Snooze** doesn't ask; stopping the snoozed ring later does.
- [ ] **Test alarm** never asks.
- [ ] Turning the check off (or deleting the alarm) while a check waits: no question, no ring again.

## 6. iPhone system alarms (iOS 26, OnCue closed)
- [ ] An alarm with a check but **no mission**: Stop on the lock screen's system alarm doesn't count as stopped. It comes back as with a mission, until you open OnCue and stop it there. Then the check follows.
- [ ] An alarm without a check and without a mission: lock-screen Stop still ends it (unchanged).

## 7. Wake-up rules
- [ ] A rule with 2 alarms and a check: stopping the first alarm doesn't ask (only the last asks). The second rings as planned.
- [ ] A rule whose alarms all have a mission: finishing the first mission quiets the rest (as before), and its check asks. Answering keeps them quiet. Not answering rings the **first** alarm again.
