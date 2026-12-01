# Milestone 8: device test checklist (work schedule calendar)

Android phone and iPhone (the `.ipa` from the **iOS sideload build** workflow). The web app works too, for setting up and checking.

## Create
- [ ] Settings → Calendars → **Add calendar** shows a fourth choice, **Work schedule** (briefcase icon).
- [ ] It opens with Mon–Fri 09:00–17:00 and every day's **Wake-up alarms** switch on.
- [ ] Name it (e.g. your job) and add a place. Leave the name empty once: the calendar is called "Work".
- [ ] Tap a day: a sheet with **From** / **Until** and the time wheel. Change the times; the row updates.
- [ ] Set Until before From (e.g. 22:00 → 06:00): it shows "(next day)" in the sheet and the list.
- [ ] Set From and Until to the same time and save: it refuses with "the start and end time can't be the same".
- [ ] **Use these hours for every working day** copies the hours to all days.
- [ ] Add Saturday in the day picker: it takes the hours you set last. Remove a day: its rows disappear.
- [ ] Turn off **Wake-up alarms** for one day: the row says "No wake-up alarms".
- [ ] **Add** (header or bottom button): you land on the calendar's page with "{name} added", a status "Work schedule · Mon, Tue, …", and **Days and times** with the summary.

## In the calendar
- [ ] Shifts appear on Today, in the calendar (week and month), and in search, in the calendar's colour, with the place.
- [ ] A night shift runs across midnight in the day view.
- [ ] Open a shift: the sheet's edit button (pencil) opens the schedule editor; the hint says it comes from your work schedule.
- [ ] Notes, colour, reminders and Hide work on a single shift.
- [ ] **Day off** on a shift: it disappears, the toast says "Day off: …", **Undo** brings it back.
- [ ] The day off is listed under **Days off** in the editor; **Undo** there brings the shift back too.

## Wake-up rules
- [ ] With a rule covering the calendar, the coming days on Settings → Wake-up rules show "For {name} at 09:00" on working days.
- [ ] The day with Wake-up alarms off doesn't ring for the shift (the rule moves to the next event that day, if there is one).
- [ ] On a shift's sheet, "Don't wake me for this" → **whole series** is the same switch: turning it on there shows the day as off in the editor, and the other way round.
- [ ] Change a day's hours: that day's wake-up alarms move with it.
- [ ] Day off on tomorrow's shift: tomorrow's wake-up alarms go (or move to the next event).

## Edit, rename, export, delete
- [ ] Change the hours of a day that has a note on next week's shift: the note stays on that shift.
- [ ] Rename the calendar on its page: the shifts get the new title.
- [ ] **Export to .ics** opens the share sheet (phone) or downloads (web); the file imports into Google/Apple Calendar as weekly events.
- [ ] Turn **Show events** off: shifts disappear and no longer wake you.
- [ ] **Remove calendar**: shifts, days off and the schedule are gone; adding a new schedule starts fresh.
- [ ] Restart the app: everything is still there.

## Report back
- Screenshots of the editor and the day sheet (phone), and anything that behaved differently.
