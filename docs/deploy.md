# Running the OnCue server (accounts and sync)

From milestone 15 the web app and the sync API run as one container on a VPS, behind Caddy, which gets and renews
the HTTPS certificate. The iPhone and Android apps and the web app all talk to it. Background: DECISIONS §23.
Prefer a managed host? See [Fly.io](#flyio-instead-of-a-vps) below: same container, no server to look after.

## What you need
- A small Linux VPS with Docker and the Compose plugin. Running OnCue needs little, but building the image on the
  server needs about 4 GB RAM (e.g. Hetzner CX23).
- A domain or subdomain with an **A record** (and AAAA if the VPS has IPv6) pointing at the VPS, e.g. `oncue.example.com`.
- Ports 80 and 443 open.

## First start
```sh
git clone <this repository> oncue && cd oncue
git checkout milestones-1-3          # the branch with the app (main is nearly empty)
cd deploy
cp .env.example .env
nano .env                            # ONCUE_DOMAIN, and ONCUE_ALLOWED_EMAILS = your email address(es)
docker compose up -d --build
```
The first build takes a few minutes. Then open `https://<your domain>`; Caddy fetches the certificate on the first request.

For a server of your own, set `ONCUE_ALLOWED_EMAILS`: without it anyone who finds the address can create an account.
The public server (oncueapp.nl) runs without it on purpose (DECISIONS §40).

## Fly.io (instead of a VPS)
The same container on Fly.io: Fly provides HTTPS (no Caddy), builds the image on its own machines, and takes daily
snapshots of the volume. `fly.toml` (repository root, on `main`) holds the settings: one always-on machine with
512 MB RAM in Amsterdam, the `oncue_data` volume on `/data`, and a health check on `/healthz`. Cost at the time of
writing: a few dollars a month; Fly asks for a credit card when you sign up.

**OnCue must run on exactly one machine** (SQLite on one volume; a second machine would get its own, empty database).
Fly's first deploy of an app with a volume creates only one machine; never scale it up.

### From the dashboard (Launch from GitHub)
1. <https://fly.io/dashboard> → **Launch an App** → **Launch an App from GitHub**. Connect GitHub when asked and
   give Fly access to the `OnCue` repository (only that one is enough).
2. Pick the **OnCue** repository. Fly reads `fly.toml` and the `Dockerfile` from the default branch (`main`).
3. **Customize deploy** (the fields can differ a little as Fly changes its dashboard):

   | Field | Value |
   |---|---|
   | App name | a name of your own, e.g. `oncue-<something>` (global on Fly; becomes `https://<name>.fly.dev`) |
   | Organization | Personal |
   | Region | Amsterdam, Netherlands (`ams`) |
   | Internal port | `8080` |
   | CPU / Machine size | shared-cpu-1x |
   | Memory | 512 MB (not the 256 MB default: .NET needs more) |
   | Environment variables | none for a public server; for a private one `OnCue__AllowedEmails` = your email address(es), comma-separated (two underscores) |
   | Postgres, Redis, Tigris, Sentry (any add-ons) | none |

4. **Deploy**. The first build takes a few minutes. When it's done, open `https://<name>.fly.dev`.
5. Check: **Machines** shows exactly **one** machine, and **Volumes** one volume `oncue_data` attached to it.
   (If you see two machines, destroy the one without a volume, or run `fly scale count 1 -a <name>`.)
6. **Deployments → Settings → Auto Deploy**: on, so every push to `main` redeploys.
7. Mail (optional, for "Forgot password"): see [Mail](#mail-forgot-password-and-confirming-addresses-resend) below.
8. Google (optional): **Secrets** → add `Authentication__Google__ClientId` and `Authentication__Google__ClientSecret`
   (the app restarts), with redirect URI `https://<name>.fly.dev/signin-google` in Google Cloud Console.
9. Your own domain (optional): **Certificates** → add `oncue.example.com` and create the DNS records shown. Then use
   that address instead of `<name>.fly.dev` everywhere below. With DNS at Cloudflare, set the record to **DNS only**
   (grey cloud): through Cloudflare's proxy the server sees Cloudflare's address instead of the visitor's, and the
   limits per address (sign-in, calendar links, sounds) are shared again.

If Fly offers to open a pull request with changes to `fly.toml` (e.g. the app name), merge it: auto deploys use the
`fly.toml` on `main`.

### From the command line (flyctl)
```sh
fly auth login
fly launch --no-deploy --copy-config --name <name> --region ams   # keeps this fly.toml, sets your app name
fly secrets set OnCue__AllowedEmails=you@example.com
fly deploy
```
Then `fly status` should show one machine.

### Afterwards
Your server URL is `https://<name>.fly.dev` (or your own domain): use it for `ONCUE_SERVER_URL` below.
Logs: dashboard → **Monitoring**, or `fly logs`. Backups: Fly snapshots the volume daily (dashboard → Volumes, or
`fly volumes snapshots list <volume id>`); for a copy of your own, `fly ssh sftp shell` and `get /data/oncue.db`,
plus the files in `/data/keys` (without the keys the stored calendar links can't be read).

## Moving your iPhone's data in (nothing is lost)
1. In GitHub → the repository → **Settings → Secrets and variables → Actions → Variables**, add
   `ONCUE_SERVER_URL` = `https://<your domain>`. Run the **iOS sideload build** (Actions → Run workflow).
   Without the variable the app still works: type the address on the sign-in screen (Server → Change).
2. Install the new `.ipa` **over the existing app**, with the same Apple ID in Sideloadly / AltStore.
   **Don't delete OnCue first**: deleting an app deletes its data.
3. On the iPhone: Settings → Account → **Create account**. Everything on the phone (calendars and their links,
   events, notes, colours, reminders, alarms, wake-up rules, work schedules, settings) is uploaded. Nothing on the
   phone changes.
4. On the web: open `https://<your domain>` → "Create account or sign in" (or Settings → Account) → sign in.
   The browser gets exactly the same data.

Do the phone first. If a device that already has its own data signs in to an account that has data too, OnCue asks
whether to keep both (merge) or use the account's data only.

## "Continue with Google" (optional)
1. <https://console.cloud.google.com> → create a project.
2. **APIs & Services → OAuth consent screen**: External, app name OnCue, your email. While it's in "Testing",
   add your Google address under **Test users**.
3. **Credentials → Create credentials → OAuth client ID → Web application**.
   Authorized redirect URI: `https://<your domain>/signin-google`.
4. Put the client ID and secret in `deploy/.env` (`GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`) and run
   `docker compose up -d`.

The button appears in the apps once the server reports Google is set up. An existing email + password account can
add Google under Settings → Account → Sign-in methods → Connect. A Google account whose email already has a
password account is **not** connected automatically: sign in with the password, then connect.

## Mail: "Forgot password" and confirming addresses (Resend)
Without this the server sends no mail, and the apps don't show "Forgot password?". Background: DECISIONS §41.
Resend's free plan covers 3,000 mails a month and 100 a day.

1. Create an account at <https://resend.com>. **Domains → Add domain**: `oncueapp.nl`, region **Ireland (eu-west-1)**.
   Leave click and open tracking off: tracking rewrites links, and a reset link must arrive as it is.
2. Resend shows the DNS records. Create them where the domain's DNS is (oncueapp.nl: TransIP → Domain → the domain →
   DNS; switch "TransIP settings" off first if the records don't show). Copy the values from Resend:

   | Type | Name | Value |
   |---|---|---|
   | TXT | `resend._domainkey` | the long key Resend shows (DKIM) |
   | MX | `send` | priority 10, `feedback-smtp.eu-west-1.amazonses.com.` (at TransIP with the dot at the end) |
   | TXT | `send` | `v=spf1 include:amazonses.com ~all` |
   | TXT | `_dmarc` | `v=DMARC1; p=none;` (oncueapp.nl has this one already) |

   At TransIP the name is only the part before the domain. These don't touch the records the domain has now.
   **Verify** in Resend: usually minutes, at most 72 hours.
3. **API Keys → Create API key**: permission *Sending access*, domain `oncueapp.nl`. It is shown once.
4. Give the key to the server; it restarts and mail is on.
   - **Fly.io:** dashboard → the app → **Secrets** → `OnCue__Mail__ResendApiKey`. The sender (`OnCue__Mail__From`) and
     the address in the links (`OnCue__PublicUrl`) are in `fly.toml`: change them there for another domain.
   - **VPS:** `RESEND_API_KEY` and `MAIL_FROM` in `deploy/.env`, then `docker compose up -d`.
5. Check: sign out, **Sign in → Forgot password?**, with your own address. The mail should come within a minute, not
   in spam (in Gmail, "Show original" says PASS for SPF, DKIM and DMARC).

**If it doesn't work:** the log says `Account mail sent: ResetPassword`, or `Account mail failed:` with Resend's code
(`validation_error`: the domain isn't verified or the sender is on another domain; `daily_quota_exceeded`: the free
plan's 100 a day). `Mail is off` at start-up: the key is set but the sender or the https address is missing. Addresses,
links and tokens are never logged. Resend's own dashboard does show each mail with its address, for 30 days on the
free plan.

**Limits:** three mails of a kind per account per hour, and 50 confirmation mails a day for the whole server
(`OnCue__Mail__ConfirmationsPerDay`), so that a run of sign-ups leaves mails for password resets. Raise it with a paid plan.

**Developing:** `dotnet run` writes mails to `src/OnCue.Web/App_Data/mail` instead of sending them. Open the `.html` and
follow the link.

## Alarm sounds from a link (M27)
Signed-in devices can turn a YouTube, SoundCloud (or other site's) link, or a direct link to a sound or video file,
into an alarm sound: the server fetches the audio with **yt-dlp**, converts it to MP3 with **ffmpeg** and sends it
back; nothing is kept on the server. The image has all three tools (yt-dlp runs YouTube's player JavaScript with
**Deno**), so a rebuild after updating is all it takes: `docker compose up -d --build`, or a Fly deploy. Without the
tools (e.g. `dotnet run` on a computer without yt-dlp and ffmpeg on PATH) the apps say "not available on this server".

- **Sites change and yt-dlp follows them.** When links that used to work start failing, rebuild without the cache so
  pip fetches the newest yt-dlp: `docker compose build --no-cache oncue && docker compose up -d` (Fly:
  `fly deploy --no-cache`).
- **YouTube often refuses servers in data centres** ("Sign in to confirm you're not a bot"); the apps then say
  YouTube refused the server. SoundCloud and direct links are rarely affected. What helps, if it keeps happening:
  give yt-dlp cookies from a browser signed in to a spare Google account (export them to `cookies.txt` in Netscape
  format, put the file on the data volume, and set `OnCue__Sounds__YtDlpArguments__0=--cookies` and
  `OnCue__Sounds__YtDlpArguments__1=/data/cookies.txt`), or a proxy (`--proxy` and its address the same way).
- **Limits:** 30 imports per hour per address (`OnCue__Sounds__ImportsPerHour`), two at a time
  (`OnCue__Sounds__MaxConcurrent`), 20 minutes of sound, 3 minutes per import. Links into private networks
  (localhost, 10.x, 192.168.x, …) are refused.
- **Memory:** a YouTube import runs Python and Deno for a moment. If imports fail and the logs or the Fly dashboard
  show the machine ran out of memory, give it 1 GB (`fly scale memory 1024`).
- **Logs** show the site and the outcome of each import (`Sound import from youtube.com: Refused`), never the link.

## Updating
```sh
cd oncue && git pull && cd deploy && docker compose up -d --build
```
Database changes are applied automatically at start-up. Add `--no-cache` to the build now and then to update yt-dlp
(see above).

## Backups
Everything is in the `oncue-data` volume: `oncue.db` (accounts and synced data) and `keys/` (the keys that keep
everyone signed in and decrypt the stored calendar links; **without them the links can't be read**).
```sh
docker compose stop oncue
docker run --rm -v deploy_oncue-data:/data -v "$PWD":/backup alpine tar czf /backup/oncue-$(date +%F).tgz -C /data .
docker compose start oncue
```
(The volume name is `<folder>_oncue-data`; `docker volume ls` shows it.) The phones keep a full copy of their data
too, so a lost server loses no data: sign in to a new one and the first device uploads everything again.

## Logs
`docker compose logs -f oncue`. The server never logs calendar links, tokens or passwords.

## Running it locally
`dotnet run --project src/OnCue.Web --launch-profile http` serves the web app and the API at http://localhost:5016,
with its data in `src/OnCue.Web/App_Data` (git-ignored). Phones can't use a plain-http server; use the VPS.
