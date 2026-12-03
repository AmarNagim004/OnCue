# M25 Widgets and alarms that are hard to silence: checklist

Update the phones (no server update needed). On the iPhone, first check the CI run of **iOS sideload build**: the step "Build the widget extension" must be green, and "Package .ipa" must not warn "This build has no widget extension". If the extension step failed, the app still works but has no widgets: send me its log.

## The stuck ring (the bug from your report)
- [ ] iPhone: an alarm with a mission rings; swipe OnCue away from recents. When the alarm comes back, open OnCue: the **ringing screen with the mission** opens (not Today).
- [ ] Do the mission: the alarm stops and **doesn't come back** (wait 5 minutes).
- [ ] Ringing, go to another page in OnCue without finishing (pull down the control centre, come back): the orange **"Your alarm is still on"** banner shows on every page and opens the mission.
- [ ] Android: the same three.

## iPhone: stopping without the mission
- [ ] OnCue in the background (not swiped away), the alarm rings: the **system alarm screen** shows on the lock screen (as in Alarmy's screenshot), not only a notification.
- [ ] Slide to stop (or press a volume or side button) without the mission: OnCue's own sound starts at once and the system alarm screen comes back after a few seconds, with the "Tap to stop" notification.
- [ ] Swipe OnCue away while it rings: the alarm rings again within about 20 s (no "OnCue was closed" notification any more).
- [ ] OnCue swiped away **before** the alarm: it rings as a system alarm. Slide to stop: it comes back within 20 s for the first 5 minutes, then every minute, until 30 minutes.
- [ ] The next day's alarm still rings after a long ignored alarm (the follow-ups don't push it out).
- [ ] **Alarms page:** under the title it says "Rings as system alarms" (or "as notifications", with the reason behind the i).

## Android: being swiped away or killed
- [ ] Ringing, swipe OnCue away from recents: the ringing screen comes back on top (with "Display over other apps" allowed) and the sound keeps going.
- [ ] Ringing, **Force stop is not part of this test** (Android cancels everything then).
- [ ] Ringing, turn the volume down with the keys: it doesn't go down; from the quick settings slider: it goes back to maximum.
- [ ] iPhone (fix 2026-12-03): set the volume low, let an alarm ring with OnCue in front and with OnCue in the background (locked): the volume goes to maximum within a second. Turn it down with the buttons: it goes back up within a second. After the mission it's back where it was.
- [ ] Leave an alarm ringing for more than 30 minutes: the sound pauses for about 5 minutes, then rings again until the mission is done. After 3 hours it gives up (a missed alarm).
- [ ] Restart the phone while an alarm rings: after the restart it rings again.
- [ ] Fresh install: saving the first alarm asks for notifications and then shows OnCue's **"Show alarms over other apps"** explainer; Allow opens the setting. It isn't asked again.
- [ ] Samsung or Xiaomi: the Alarms page shows the card for the battery setting and the button opens it.

## Widgets: Android
- [ ] The widget gallery shows **Up next**, **Next alarm** and **Tasks** with their descriptions (Dutch names on a Dutch phone).
- [ ] **Up next** 2×2: the current or next class with "in 25 min" or "Now · until 10:30", its time, the room and floor, the calendar colour; an alarm icon when a wake-up alarm wakes you for it.
- [ ] Resized to 4×2: the next two or three events on the right. 4×4: today's agenda and "3 tasks today".
- [ ] After the last class: "Nothing more today" with tomorrow's first event.
- [ ] The countdown updates (every minute in the last hour) without opening OnCue.
- [ ] Tap the event: OnCue opens with its sheet. Tap a row: that event's sheet.
- [ ] **Next alarm** 2×1: day and time; 2×2: also the label ("Your day starts with Web App at 09:00"), the rest of the wake-up series and "Tuesday skipped". Tap: Automatic alarms for a wake-up alarm, Alarms for your own.
- [ ] **Tasks** 4×2: today's tasks with the project colour on the check; tap the check: it ticks, then folds away; the task is done in OnCue (and on the other devices after sync). A repeating task makes its next one.
- [ ] Tap a task: its sheet opens. Tap +: Plan opens with quick add focused.
- [ ] Light and dark phone theme: the widgets follow; text on orange is dark.
- [ ] After midnight (without opening OnCue): Today/Tomorrow labels are right and today's tasks are the new day's.
- [ ] Switch OnCue to Dutch in Settings: the widgets switch too.
- [ ] Before OnCue was ever opened (fresh install, widget placed first): "Open OnCue once".

## Widgets: iPhone
- [ ] **App Group under sideloading (the go/no-go):** after installing with Sideloadly, the gallery shows OnCue's widgets and they show your data, not "Open OnCue once" (open OnCue once first). Note how many App IDs the install used. AltStore too, if you use it.
- [ ] **Settings → About → Widgets** says "Updated …" with a recent time. "Not connected" means the installer didn't grant the App Group; the widget then says "Can't reach OnCue's data".
- [ ] After a re-install or the 7-day refresh the widgets still show data.
- [ ] Up next small, medium and large; lock screen rectangular and inline. The titles are hidden while the phone is locked (if "Allow access when locked" is off for widgets).
- [ ] Next alarm small; lock screen circular, rectangular, inline.
- [ ] Tasks medium and large: tap the check: it shows ticked; open OnCue: the task is done there, and the widget folds it away.
- [ ] Tapping a widget opens the right place (event sheet, Automatic alarms or Alarms, quick add).
- [ ] **Google sign-in still works** (the `oncue` link scheme is now registered for widgets).

## Not built yet
- [ ] (Spike, later) AlarmKit's stop button running an OnCue action with OnCue closed (5f), and the diagnostics build (5g): does an AlarmKit alert interrupt OnCue's sound, does the volume hold work while locked, what do overlapping follow-ups do, how many AlarmKit alarms fit.
