# Milestone 12: device test checklist (Dutch)

On an iPhone (the `.ipa` from the **iOS sideload build** workflow), an Android phone, and a browser.

## Device language
- [ ] Phone language Dutch, fresh install: onboarding, Today, Agenda, Wekkers and Instellingen are in Dutch from the first screen. Weekdays read ma/di/wo…, and the week starts on Monday.
- [ ] Phone language English: everything is in English.
- [ ] Phone language something else (e.g. German): English text, German date formats.
- [ ] iPhone: the first alarm permission prompt (AlarmKit) and the Steps mission's motion prompt are in Dutch on a Dutch phone.

## Settings → Weergave → Taal
- [ ] Pick **English** on a Dutch phone: the app reloads in English, and times stay 24-hour.
- [ ] Pick **Nederlands** on an English phone: the app reloads in Dutch.
- [ ] Pick **Automatisch**: back to the phone's language. The hint below names the phone's language.
- [ ] Close and reopen the app (swipe it away): the choice is kept.
- [ ] Browser: the same three, and a page refresh keeps the choice.

## Per-app language
- [ ] iPhone: Settings → OnCue → Language → Nederlands (with the phone in English). OnCue opens in Dutch when Taal is Automatisch.
- [ ] Android 13+: Settings → Apps → OnCue → Language → Nederlands. The same.

## Alarms and reminders after switching
- [ ] Set an alarm, then switch the language. When it rings, the alarm screen, the notification (Android) or the system alarm (iPhone: title, Stop, Snooze) is in the new language.
- [ ] A reminder set before the switch arrives in the new language ("… over 15 min", "Verdieping 4").
- [ ] Android: Settings → Apps → OnCue → Notifications shows the categories in the new language (Wekkers, Herinneringen…).
- [ ] The buttons on a reminder notification (Sluimer, Begrepen, Openen) are in the new language after reopening the app.

## Reading it through
- [ ] Walk through every screen in Dutch: nothing English left, nothing cut off or wrapping badly (long Dutch words in buttons and segmented controls), nothing that reads oddly. Note any text to change.
