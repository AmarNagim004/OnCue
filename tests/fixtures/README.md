# Test fixtures

All data here is **fake**. Names, UIDs and tokens are invented; no real feed content is ever committed.

- `hr-sample.ics`: mirrors the structure of the Hogeschool Rotterdam timetable feed (Ical.Net producer,
  Europe/Amsterdam VTIMEZONE, `TZID` + `VALUE=DATE` all-day event, `\n`-escaped descriptions, folded lines)
  and every LOCATION format the HR parser handles: single room, room + address, variant suffix, comma lists,
  `ONLINE`, `n.v.t.`, ground floor, and free text.
- `rfc-edge-cases.ics`: RRULE + EXDATE + RECURRENCE-ID across the March DST change, an event spanning the
  October DST change, escaped commas, CANCELLED, floating time, a broken event, multi-day all-day,
  duplicate UIDs, a folded summary, DURATION instead of DTEND.
