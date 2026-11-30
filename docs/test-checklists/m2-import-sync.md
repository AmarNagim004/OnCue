# Milestone 2: device test checklist

Test on **real phones** with your own HR timetable link. Never paste the link anywhere except the app.
Use a Release build for the timing items.

```powershell
dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release
```

## Brand
- [ ] Home-screen icon: Midnight tile with the OnCue mark, not clipped by round, squircle or teardrop masks.
- [ ] Splash: mark on Midnight, then the Paper-coloured app. No white flash, in light or dark mode.
- [ ] Headings use Outfit, body text Inter. Times don't jump while counting down (tabular figures).
- [ ] Primary buttons and the "+" button are orange with dark (Midnight) text.

## First run & HR preset
- [ ] A fresh install opens the welcome flow. "Get started" leads to "Add your calendar".
- [ ] Hogeschool Rotterdam → "Open the HR manual" opens the browser (behind HR login).
- [ ] Copy your HR link in the browser, back in the app tap **Paste**:
  - [ ] iOS shows its "Allow paste" prompt, but only when you tap Paste, never on its own;
  - [ ] the link is accepted ("That's a valid HR timetable link").
- [ ] A random link (e.g. https://example.com/a.ics) shows the "isn't an HR timetable link" error.
- [ ] **Add my timetable** → toast "Calendar added · N events" → "You're all set" → Today.
- [ ] Settings → Calendars shows the HR calendar as `mobile-web.hr.nl ••••`. The token is never visible anywhere.

## Today
- [ ] "Next up" shows your next real class (not a "Keuzevakken" n.v.t. placeholder), with the countdown, room pill(s) and floor, address and course code.
- [ ] During a class it says "Now · ends in …" with a progress bar.
- [ ] The schedule lists today's classes, with past ones dimmed and the orange now-line between past and upcoming.
- [ ] "Tomorrow" shows your first class and its room.
- [ ] Pull down: the orange refresh disc appears, there's a haptic at the threshold, and on release it syncs ("Up to date").

## Rooms & floors (compare with the HR site)
- [ ] `WD.04.002 (Wijnhaven 103)` → room WD.04.002, Floor 4, Wijnhaven 103.
- [ ] `H.5.314-T60` → room H.5.314-T60, Floor 5.
- [ ] Two rooms (`H.1.114, WD.04.002`) → two pills with their own floors.
- [ ] `ONLINE` → "Online" pill. `n.v.t.` → no location.
- [ ] Floor 0 → "Ground floor".

## Calendar
- [ ] Week strip swipes and snaps a week at a time, with a haptic tick. The same weekday stays selected.
- [ ] Dots appear on days with classes, in the calendar's colour.
- [ ] Day timeline scrolls to now (today) or the first class. Overlapping events sit side by side.
- [ ] Month view (top-right icon): tapping a day animates into that day.
- [ ] Tapping an event opens the detail sheet (drag to peek/half/full; Android back closes it).

## Sync
- [ ] Close the app for 7+ hours (or change the refresh interval to 1 h): on reopening, it syncs on its own.
- [ ] Airplane mode + pull to refresh → "No connection". Events stay visible; Settings shows the error and the last good sync.
- [ ] **Overlay survival (prepares M3):** no notes UI yet. Verify in M3.
- [ ] Android: leave the phone idle for a few hours with the app closed. The calendar has synced in the meantime (Settings → Calendars shows a recent "Synced …").

## Open with
- [ ] Android: tap a `webcal://` link (e.g. in a mail) → OnCue opens "Subscribe with a link", pre-filled.
- [ ] Android: open a downloaded `.ics` file from Files → "Open with OnCue" → imported.
- [ ] iOS: share or open an `.ics` from Files/Mail → "Open in OnCue" → imported.
- [ ] iOS: tap a `webcal://` link in Safari → OnCue opens with the link pre-filled.

## Web
- [ ] Add the HR link on the web version: it syncs through the server proxy, and the browser's network tab shows a POST with no token in the URL.
- [ ] Reload the page: the calendar is still there (IndexedDB).
- [ ] Import a `.csv` export from Google Calendar; for an unknown CSV, map the columns by hand.
