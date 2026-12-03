# Installing OnCue on an iPhone (sideloading)

There is no Mac in this project's setup, so iPhone builds come from GitHub Actions: the **iOS sideload build**
workflow (`.github/workflows/ios-sideload.yml`) builds an **unsigned** `.ipa` on a macOS runner. A sideloading tool
signs it with your own Apple ID when it installs it on your phone.

## Get the .ipa
1. Open the repository on GitHub → **Actions** → **iOS sideload build**.
2. Open the latest green run for your branch (it runs on every push to `main` that changes `src/`; for another branch use **Run workflow** and pick it).
3. Download the artifact `OnCue-<version>-<commit>-unsigned.ipa` (GitHub delivers it zipped; unzip it once).
   Tags named `v*` also attach the `.ipa` to a GitHub release.

## Install it
Use one of these on a Windows PC or Mac, with the iPhone connected by cable:
- **Sideloadly** (sideloadly.io): drag the `.ipa` in, enter your Apple ID, Start.
- **AltStore** (altstore.io): install AltServer + AltStore, then open the `.ipa` from AltStore on the phone.

Then on the iPhone: **Settings → General → VPN & Device Management** → trust your Apple ID's developer profile,
and on iOS 16+ turn on **Settings → Privacy & Security → Developer Mode** (the phone restarts once).

## Limits of a free Apple ID
- The app stops opening after **7 days**; re-install (AltStore can refresh it automatically over Wi-Fi).
- At most **3** sideloaded apps at a time.
- The bundle id may be changed by the tool (e.g. a suffix); that's fine for OnCue.
- **Time-sensitive notifications** need an entitlement that free accounts don't get, so alarm notifications are
  delivered as normal ("active") notifications: they don't break through Focus. See DECISIONS §10.

## Widgets
The widgets get OnCue's data through a shared **App Group**. The sideloading tool has to grant it to both the app
and its widget extension (they count as two App IDs on a free account). It may rename the group; OnCue reads the
real name from the installed app. To check: **Settings → About → Widgets** in OnCue.
- "Updated …": the widgets have data. If one still says "Open OnCue once", remove it and add it again.
- "Not connected": the installer didn't grant the App Group. Reinstall, and with Sideloadly check that it doesn't
  remove app extensions or entitlements (advanced options). AltStore registers the group itself.
- "Couldn't update": the reason is shown under it.

## What to test
Follow `docs/test-checklists/m4-reminders.md` and `docs/test-checklists/m5-alarms.md` (iPhone sections).
