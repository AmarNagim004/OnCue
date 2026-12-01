# Milestone 10: device test checklist (phone feedback)

On an iPhone (the `.ipa` from the **iOS sideload build** workflow) and, if you have one, an Android phone.

## Time wheel in sheets
- [ ] Tap **+** → **Event**. Scroll the hours and minutes up and down many times, slowly and quickly: the sheet stays where it is.
- [ ] Dragging the grey handle or the title row still moves the sheet, and dragging it down closes it.
- [ ] The same in the reminder and wake-up time pickers.

## New alarm
- [ ] **+** → **Alarm** (or Alarms → +): no day is selected and it says **Once**. Save: it rings once and turns itself off.

## Swipe left to delete
- [ ] Alarms: swipe an alarm a little to the left: a red **Delete** appears and stays. Tap it: the alarm is gone, **Undo** brings it back.
- [ ] Swipe an alarm all the way (or quickly): it's deleted without the button. A small tick when you pass halfway.
- [ ] Scrolling the alarm list up and down never opens a swipe. A plain tap on an alarm still opens the editor; a swipe doesn't.
- [ ] Today: swipe one of your own events (made with + → Event): **Delete**, with Undo. For a repeating one, only that day goes.
- [ ] Today: swipe a lesson from a subscribed calendar: the button says **Hide**; it disappears, Undo brings it back.
- [ ] An open row closes when you tap elsewhere or start swiping another.

## + menu and quick alarm
- [ ] On Today and Calendar, **+** shows three options above it: **Quick alarm**, **Alarm**, **Event**, over a dimmed page. The + turns into ×. Tapping outside (or Android back) closes it.
- [ ] **Quick alarm**: tap **+30 min** and **+5 min**: "In 35 min" and the right "Rings at". **Clear** resets. **Set**: a message "Quick alarm set for …" with Undo.
- [ ] Set a **+1 min** quick alarm and lock the phone: it rings after a minute (to the second, give or take a few).
- [ ] After you stop it, it's gone from the alarm list. A snoozed quick alarm stays until it has rung again.
- [ ] Turning a quick alarm off in the list removes it (Undo puts it back on).

## Ringing: volume and buttons
- [ ] Android: set the alarm volume low, test an alarm: it rings at full volume. Press volume down while it rings: nothing changes, the ringing screen stays. After Stop the volume is back where it was.
- [ ] iPhone, with OnCue open (Alarms → an alarm → **Test alarm**): the phone volume goes to 100 %. Press the volume buttons: it stays at 100 % and the ringing screen stays; no volume pop-up. After Stop your volume is back.
- [ ] iPhone, locked (system alarm): press a volume button while it rings. Expected (iOS, can't be changed): it stops. With a mission, it rings again about a minute later.
- [ ] iPhone system alarm: the **Snooze** button text is dark on orange and readable; Stop shows ✕.

## Ringing screen look
- [ ] The bell rings with ripples around it, the alarm's name sits in a pill under the time, faint stars at the top. With Reduce Motion on, nothing moves.

## Report back
- Whether the wheel ever still moves the sheet, how the swipe feels, and a screenshot of the ringing screen and of the + menu.
