# Milestone 6: device test checklist (wake-up rules)

Wake-up alarms are normal alarms underneath, so the M5 checklist (ringing, lock screen, volume, reboot) still
applies. Test on a **real phone** with your HR timetable added. Android build:

```powershell
dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release
```

iPhone: install the unsigned `.ipa` from GitHub Actions (see `docs/ios-sideload.md`).

Tip: to test without waiting for tomorrow morning, add your own event (+ → New event) 70–80 minutes from now,
and use a rule with **Every day** and a 60-minute lead. The first alarm then rings in 10–20 minutes.

## Setting up
- [ ] Settings → **Wake-up rules** (no longer "Soon"). With no rules: an intro card with **Add a rule**.
- [ ] Alarms page without rules shows "Wake up for your first event"; tapping it opens a new rule.
- [ ] New rule: the **With your calendar** card shows the next 3 days with your real first event and the alarm times, and updates as you change days, lead time, number of alarms, spacing and online lead time.
- [ ] Days, calendars (All calendars off → pick some), mission + "Mission only on the last alarm", sound preview, snooze, name: all save. Save → toast "N wake-up alarms set for the coming week".
- [ ] Saving the first rule asks for notifications if you never answered that question.

## What counts
- [ ] HR placeholder blocks (location "n.v.t.") never become the first event.
- [ ] An event you mark **Don't wake me for this** (this one or the whole series) is skipped: the next event of that day gets the alarms. Turning it back on moves the alarms back.
- [ ] Hidden events, all-day events and cancelled events don't count.
- [ ] Add a word under **Never wake me for** that matches a title: that event stops counting (the Coming days list updates).
- [ ] An ONLINE first event uses the online lead time when that's turned on.

## Guard rails
- [ ] **Never before 05:30**: with a 06:00 class and a 60-min lead, the alarms are 05:30, 05:35, 05:40 (moved later, not dropped).
- [ ] **Skip** on Today's Tomorrow card: alarms gone, "Wake-up alarms skipped" with **Undo**; Undo brings them back.
- [ ] The day switches under Wake-up rules → Coming days and on the Alarms page do the same for any day.
- [ ] **Vacation mode** (with and without a last day): no wake-up alarms; they come back the day after the last day. Your own alarms still ring.

## Alarms page and editor
- [ ] Wake-up section: one card per day ("Tomorrow · For Web App. Development at 9:00") with time pills; the last pill shows the mission icon.
- [ ] Tap a pill → **Wake-up alarm** editor: "Alarm 2 of 3 before …", no repeat/delete, **Edit the wake-up rule** link.
- [ ] Change the time 10 minutes earlier and the sound, then save. The pill gets a dot; the editor says "You changed this alarm". **Reset to the rule** restores both.
- [ ] In the editor, **This alarm on** off + Save: only that pill is crossed out and it doesn't ring; the rest of the series does. It stays off after the next sync.

## Ringing
- [ ] Mission only on the last alarm: the first alarms stop with **Stop**; the next one still rings 5 minutes later; the last needs the mission.
- [ ] With the mission on every alarm: finishing the mission on the first alarm turns off the rest of that morning (the Alarms page shows them off).
- [ ] The ringing screen title is "<event> at <time>" (e.g. "Web App. Development at 9:00").
- [ ] iPhone: open the app halfway through an unanswered series. The ringing screen shows the **latest** alarm (with its mission), and the notifications stop after the mission.

## Timetable changes
- [ ] Change tomorrow's first event in the feed (or wait for a real change). After the next sync the alarms move, and a **quiet** notification says "Tomorrow now starts at 11:00 · … · alarms moved to 10:00 – 10:10". Tapping it opens the event.
- [ ] Tomorrow's first event cancelled → alarms off, notification "No wake-up alarm tomorrow".
- [ ] Editing your own event or a rule does **not** send that notification (you made the change).
- [ ] Once the first alarm of the morning has rung, a sync doesn't move or delete that morning's alarms.
- [ ] Leave the phone untouched overnight (Android): the background refresh picks up a feed change and the alarms move without opening the app.
- [ ] Change the phone's time zone: the alarms still ring the same time before the event.
- [ ] iPhone: with a full week of rules, all alarms of the next couple of days are armed (Settings → Reminders still schedules reminders); later days fill in when the app is opened.
