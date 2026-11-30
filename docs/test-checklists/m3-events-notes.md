# Milestone 3: device test checklist

Test on **real phones** (Android and iPhone) with your HR timetable added. Use the phone's own on-screen keyboard, not a hardware keyboard.

```powershell
dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release
```

## Quick add
- [ ] Tap "+" before 21:00: the start is the next half hour today. After 21:00: Tomorrow 09:00.
- [ ] Type a title, pick Today/Tomorrow, spin the wheel, pick a length: the summary line updates.
- [ ] **Save** closes the sheet and shows "Added for …" with **Open**, which opens the new event.
- [ ] The first save after a cold start is instant (no multi-second spinner).
- [ ] "More options" opens the editor with the title, day, time and length filled in.

## Keyboard (the main thing to check on a phone)
- [ ] Quick add: tapping Title lifts the sheet to full height; the field and the **Save** button stay visible above the keyboard.
- [ ] Event sheet → Notes → Add a note: the text box and the formatting bar stay above the keyboard while typing several lines.
- [ ] "Wrong room or floor?": both fields stay visible while typing; the Floor field shows a number keyboard.
- [ ] Editor page: Room / Floor / Address fields scroll into view above the keyboard; the tab bar and "+" are hidden while typing.
- [ ] Dismissing the keyboard puts everything back (no gap at the bottom of sheets or pages).
- [ ] Rotate the phone with the keyboard open: nothing ends up behind it.

## Notes
- [ ] B / list / checklist buttons work without closing the keyboard.
- [ ] Enter on a list or checklist line continues it; Enter on an empty item ends the list.
- [ ] Type, then close the sheet straight away: reopening shows the text (autosave on close).
- [ ] "Saving…" / "Saved" appears next to the toolbar.
- [ ] Tap **Done**: bold renders bold and checkboxes are tappable. Ticking strikes the item through and saves.
- [ ] The event card in Today/Calendar shows the notes icon and "1/2"-style checklist progress.
- [ ] Pull to refresh the HR calendar: notes on HR classes are still there.

## Event editor
- [ ] All-day: From/Until dates; a 3-day event shows on each day in the Calendar.
- [ ] Moving the start keeps the length; an end before the start shows "(next day)".
- [ ] Room `H.5.314` with Floor blank → card shows Floor 5. Room `Aula` + Floor 0 → "Ground floor".
- [ ] Repeat **Weekly** × 10 → ten occurrences, at the same local time across the end of March (DST).
- [ ] Custom: every 2 weeks on Mon + Wed until a date → only those days.
- [ ] Edit the title of a repeating event: notes on its occurrences stay.
- [ ] Delete from the editor (tap twice) removes all repeats.

## Event sheet
- [ ] Drag the sheet between peek / half / full; fling down closes it.
- [ ] **Android back closes the sheet first**, then goes back a page (also after visiting Search or Settings first).
- [ ] Reminder chips toggle and stay selected after reopening. (Notifications arrive in M4.)
- [ ] "Don't wake me for this" → "Whole series" on an HR class: reopen another class of the same course; it's on there too.
- [ ] Colour: pick one; the card bar changes. "Use the calendar colour" resets it (imported events).
- [ ] Hide this one → toast with **Undo**; Hide the whole series → all classes of that course disappear from Today and Calendar.
- [ ] Wrong room or floor? → correct it → the new room/floor shows on the card, Next up, timeline and in search. "Use the calendar's room" undoes it.
- [ ] A repeating own event: Delete → **Only this one** removes just that day.

## Search
- [ ] The magnifier on Today and Calendar opens Search with the keyboard up.
- [ ] Find a class by title, room code (`WD.04.002`), course code, teacher (accents don't matter), and by a word from a note (snippet shown).
- [ ] Upcoming results first, then "Earlier". Tapping a result opens its sheet.

## Export
- [ ] Settings → Calendars → My events → **Export to .ics**: the share sheet opens (phone) / a file downloads (web).
- [ ] Open the file in Google Calendar or Apple Calendar: events, repeats, skipped days, location and reminders come through.

## Regression (M1/M2)
- [ ] HR sync still works (pull to refresh, "Up to date").
- [ ] Dark mode: sheet, editor, notes and search look right.
