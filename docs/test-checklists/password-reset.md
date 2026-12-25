# Forgot password and email confirmation: checklist

Needs mail on the server (`docs/deploy.md`, "Mail") and an app build from this version or later. Use a test account, not
your own, for the first round. Background: DECISIONS §41.

## Mail arrives
- [ ] Sign in → **Forgot password?** (only there when mail is on) → your address → "Check your email".
- [ ] The mail comes within a minute, from "OnCue", not in spam. In Gmail, "Show original": SPF, DKIM and DMARC say PASS.
- [ ] It looks right in the iPhone's Mail and in Gmail, in light and dark mode: the button is orange with dark text.
- [ ] With the app in Dutch the mail is Dutch.
- [ ] An address without an account gives the same "Check your email", and no mail.

## New password
- [ ] The button opens `oncueapp.nl` on "New password". Also from Gmail's built-in browser, and after "Open in Safari".
- [ ] The phone's password manager offers to make and save a password.
- [ ] A short password is refused; after that a good one still works: "Password changed".
- [ ] The app that was signed in asks to sign in again within two minutes, or right after "Sync now". Alarms still ring and nothing is gone.
- [ ] Sign in with the new password: it syncs again, without the question about both having data. The old password doesn't work.
- [ ] The same link again: "This link doesn't work any more" → **Send a new link**.
- [ ] A link older than an hour: the same.

## Confirming the address
- [ ] A new account gets "Confirm your email for OnCue", and works without confirming.
- [ ] Settings → Account shows "Email address: Not confirmed yet" with **Send link**. After opening the link the row is gone (reopen the page).
- [ ] An account from before this version shows the row too; **Send link** works for it.

## Server
- [ ] The log says `Account mail sent: ResetPassword`, without addresses or links.
