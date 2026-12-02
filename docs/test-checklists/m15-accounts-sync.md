# M15 Accounts and sync: device checklist

Needs the server running on your VPS (`docs/deploy.md`) and the repository variable `ONCUE_SERVER_URL` set before
the iOS build. Tick each line on a real device.

## Before you start (iPhone already in use)
- [ ] Note what's on the iPhone now: calendars (and their event counts), a few notes, alarms, wake-up rules, a work schedule.
- [ ] Install the new `.ipa` **over** the existing OnCue with the same Apple ID (don't delete the app first).
- [ ] OnCue opens with everything still there (nothing has synced yet; signed out).

## First sign-in on the iPhone (account is empty)
- [ ] Settings → Account shows "Use OnCue on all your devices" with Sign in / Create account.
- [ ] Create account → the server field already shows your domain (or type it under Server → Change).
- [ ] After "Create account": a short "Setting up sync…", then "Signed in. Your data is in sync." and the Account page with your email and "Synced just now".
- [ ] Nothing changed on the phone: same calendars, events, notes, colours, alarms (still armed: check the next ring time), wake-up rules.
- [ ] Wrong password on a second try shows "Wrong email or password." Five wrong attempts lock the account for 15 minutes.

## The web
- [ ] Open `https://<your domain>` in a browser you haven't used for OnCue → welcome screen → "Already use OnCue? Sign in".
- [ ] After signing in you land on Today with exactly the iPhone's data: calendars (Settings → Calendars, with the same event counts), notes on events, hidden events, alarms (Alarms page), wake-up rules, work schedules, reminder settings.
- [ ] Settings → Calendars → the HR calendar → Refresh works on the web (the link came along, encrypted).
- [ ] Reload the page: still signed in, same data.

## Changes both ways
- [ ] Web: add a note to an event. Within ~2 minutes (or on reopening OnCue) it's on the iPhone.
- [ ] iPhone: add an alarm. Web (Alarms page, after "Sync now" or within 2 minutes) shows it.
- [ ] Web: turn that alarm off. iPhone: after opening OnCue it's off **and no longer rings** (check the next ring / AlarmKit).
- [ ] iPhone in flight mode: change an alarm's label. Web: change the same alarm's label later. iPhone back online, open OnCue: the web's (newer) label wins on both.
- [ ] Delete an own event on one device; it disappears on the other.
- [ ] Settings → Account → "Sync now" shows "Syncing…" then "Synced just now".

## Background (iPhone)
- [ ] Leave OnCue in the background (as for alarms). Add an alarm on the web. Within a few minutes it's armed on the iPhone without opening OnCue (keep-alive running). With OnCue closed it arrives at the next background refresh or open.

## Google (only if you set it up)
- [ ] Web: sign out → Sign in → "Continue with Google" with an address that has no OnCue account yet → creates an account (empty) and signs in.
- [ ] Web: with the email + password account signed in → Settings → Account → Google → Connect → after Google, "Connected".
- [ ] iPhone: sign out (keep data) → Sign in → "Continue with Google" opens the system sheet → back in OnCue, signed in to the same account, nothing lost.
- [ ] A Google account whose email already has a password account shows "…Sign in with your password, then connect Google in Settings → Account".

## Sign out, choices, delete
- [ ] iPhone: Sign out → "Sign out, keep data here": everything stays on the phone; Settings → Account is signed out.
- [ ] Sign in again → "This device and your account both have data" → Keep both: nothing duplicated or lost.
- [ ] Web (a shared computer): Sign out → "Sign out and clear this device": the web shows the welcome screen; signing in brings everything back.
- [ ] (Optional, on a test account) Delete account → the account is gone; the device keeps its data.

## Android (if you use it)
- [ ] Same first sign-in and both-ways checks as the iPhone.
- [ ] "Continue with Google" opens a Chrome Custom Tab and returns to OnCue.
- [ ] Background job: an alarm added on the web arrives within the hour with OnCue closed.

## Server
- [ ] `docker compose logs oncue` shows no calendar links, tokens or passwords.
- [ ] The backup command in `docs/deploy.md` produces a `.tgz` with `oncue.db` and `keys/`.
