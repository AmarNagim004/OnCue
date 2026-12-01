# Milestone 4: device test checklist (reminders)

Notifications must be tested on **real phones** (Android and iPhone), with your HR timetable added.
Tip: to get a reminder quickly, quick-add an event that starts 20 minutes from now (the default reminder is 15 min before),
or use **Settings → Reminders → Send a test reminder**.

```powershell
dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release
```

## First run and permission
- [ ] Fresh install: onboarding shows **Know where to go, on time** with a sample notification *before* any system prompt.
- [ ] Choose a lead time (Off / 5 / 15 / 30 min), tap **Allow notifications**: only now does the system prompt appear (Android 13+ / iOS).
- [ ] Tap **Not now** on a second fresh install: no system prompt. Settings → Reminders then shows **Allow notifications**, which does prompt.
- [ ] Deny the prompt: Settings → Reminders shows **Notifications are turned off** with **Open settings**, which opens the app's notification settings. Turn them on, come back: the card switches to **Reminders are on** (may need leaving and re-entering the page).
- [ ] Android 12 or older (if you have one): no prompt; reminders just work.

## Reminder content
- [ ] An HR class arrives as "**{course} in 15 min**" with "**WD.04.002 · Floor 4 · Wijnhaven 103**" style text.
- [ ] A class in two rooms: "H.1.114 (floor 1) or WD.04.002 (floor 4)". An ONLINE class: "Online". Floor 0: "Ground floor".
- [ ] A room you corrected ("Wrong room or floor?") shows the corrected room in the reminder.
- [ ] An own event without a room shows its time ("10:00 – 11:00").
- [ ] A "1 day before" reminder reads "… tomorrow at 09:00".
- [ ] It arrives **on time** (within a minute) with the phone locked and idle for a while (Doze), also with the app swiped away.

## Actions
- [ ] **Snooze 5 min**: the notification goes away and comes back 5 minutes later with the same text (countdown updated).
- [ ] **Got it**: the notification goes away; with repeats on, no more repeats arrive for it.
- [ ] **Open** / tapping the notification: the app opens on that event's sheet. Also from a cold start (app swiped away first).
- [ ] The same three actions work when the app was not running (swipe it away, wait for a reminder, tap Snooze / Got it).
- [ ] Swiping a repeating reminder away does **not** stop the repeats (only Got it does).

## Repeat until Got it
- [ ] Settings → Reminders → Repeat every 2 min, 3×: a reminder comes back three times, 2 min apart.
- [ ] With two reminders on one event (15 and 5 min), the 15-min repeats stop when the 5-min reminder arrives.
- [ ] Repeats never continue after the event has ended.

## Defaults and per-event choices
- [ ] Settings → Reminders lists each calendar with its default; tapping one jumps to its Reminders chips.
- [ ] Change the HR calendar default to 10 min: classes without their own choice now remind 10 min before.
- [ ] Event sheet: the chips show the calendar default with "From the calendar's default reminders". Tap a chip → "Set for this event" + **Use calendar default** resets it.
- [ ] All-day events get no reminder unless you set one on the event (then counted from 09:00).
- [ ] Hidden events, hidden series, cancelled classes and disabled calendars give no reminders.
- [ ] Master switch off: nothing arrives (Settings shows "Reminders are paused"). On again: they're back.

## Quiet hours
- [ ] Turn on quiet hours covering "now" (e.g. from 1 hour ago until 1 hour from now) and send yourself a reminder: it arrives **silently** (no sound, no vibration; Android: in the "Reminders during quiet hours" channel).
- [ ] Outside quiet hours, reminders make the normal sound and appear as a heads-up banner.
- [ ] Android: Settings → Apps → OnCue → Notifications shows two categories: **Reminders** and **Reminders during quiet hours**.

## Rolling window (iOS 64 limit) and rescheduling
- [ ] With the HR timetable (many classes), Settings → Reminders shows "N reminders scheduled · next …" and, on iPhone, "Scheduled up to …" when the window is full.
- [ ] Leave the phone a few days without opening OnCue: reminders keep coming (background refresh rolls the window); if the window ran out, a quiet "Keep your reminders coming" notification appears.
- [ ] Pull to refresh after the timetable changed upstream (moved class): the reminder moves with it.
- [ ] Reboot the phone (Android): reminders still arrive without opening the app first.
- [ ] Change the phone's time zone: reminders still fire at the right local time after opening the app.

## Web (desktop or phone browser)
- [ ] Settings → Reminders shows the note that reminders only arrive while OnCue is open in a tab.
- [ ] Allow notifications in the browser, keep the tab open (it may be in the background): the reminder appears with **Snooze** / **Got it** buttons (Chrome/Edge). Clicking it focuses the tab and opens the event.
- [ ] Block notifications for the site: the page says how to allow them in the browser.
