# M21 Desktop and sprint feedback: checklist

No server update needed first (sprint history is a new field on the existing `sprints` documents). Install the new `.ipa` / Android build over the existing app; reload the web app.
Tick each line on a real device, in Dutch and in English where it says so.

## Desktop web
- [ ] **Welcome** (private window): centred, no scrollbar.
- [ ] **Today:** the project cards start and end in line with the Schedule cards above them; with many projects they wrap.
- [ ] **Agenda:** uses the width of the window; no sideways scrollbar, also with an event's panel open.
- [ ] Friday: Rubosoft werk has the full width and Van Dalen Markt lies on top of it, readable. Hover a short event, also coming from the long event below it: it stays on top and opens to its full title and time. Tuesday's Studieloopbaan and Rubosoft werk (30 minutes apart) sit side by side.
- [ ] **Project (Professional):** the columns are separate boxes and fill the page, in dark and light. With six columns of your own a sideways scrollbar appears.
- [ ] Open a task in a project, then go to Plan, Vandaag, Agenda (sidebar), and use the browser's back: the panel is closed every time. Open a linked note from a task and go back: the task is open again.

## Phone
- [ ] **Vandaag:** the project strip starts at the page margin, not at the screen edge; swiping it still snaps.
- [ ] **Agenda (day):** a short event during a longer one lies on top and opens on tap.
- [ ] Swipe away OnCue and open it from a reminder: its event opens.

## Tasks on events
- [ ] Add two tasks in an event's details: the event shows a checklist with "0/2" in the week, the day and on Vandaag. Tick one: "1/2". Tick both: a green check. Delete them: no mark.
- [ ] An all-day event with a task shows the mark too.

## Sprints
- [ ] Close a sprint with unfinished tasks and a planned next sprint: the tasks are listed, the button follows the choice ("Naar Sprint 2 en afsluiten" / "Naar backlog en afsluiten"), and **Sprint open houden** does nothing else.
- [ ] Without a planned sprint there is no choice, only "Naar backlog en afsluiten". A task from Bezig is in the Backlog column afterwards.
- [ ] All finished: "Alle taken zijn af." and "Sprint afsluiten".
- [ ] The finished sprint opens to its goal, burndown, finished tasks, and unfinished ones with where they went. Tap a task: its sheet opens. Rename and delete tasks: the history stays the same.
- [ ] The board doesn't show the finished sprint's tasks; Afgerond ends with "1 in afgeronde sprints", which opens the history (from /plan it opens the project).
- [ ] Open a finished task from the history and untick it: it's back on the board, and stays there when ticked again.

## The i
- [ ] Task sheet, project editor, event details, Herinneringen, Wekregels, a calendar's settings: tapping an i opens the explanation below the title and tapping again closes it. In the project editor, tapping the i doesn't flip the switch.
- [ ] VoiceOver / TalkBack reads "Meer over …" and whether it's expanded.
- [ ] Warnings are still visible without tapping (e.g. steps mission without permission; the iPhone note on Wekkers).

## Sync (two devices on one account)
- [ ] Close a sprint on device A: device B shows the same history after a sync.
