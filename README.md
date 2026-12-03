# MyWatchlist

A small, mobile-first .NET 11 Blazor Server app that shows what's new on **Prime Video** and **HBO Max**, using data from TMDB (watch-provider data by JustWatch). It also lets you mark titles as seen, rate them, and see a ranked list of what you haven't watched yet. Data is stored in SQLite. It runs well on a Raspberry Pi.

## Features

| Tab | What it shows |
|---|---|
| **Discover → What's new** (default) | Titles just added to a service (see "How 'new' works") plus releases from the last 90 days (`Catalog:WhatsNewDays`), newest first. Cards show "+ date" for additions and the release date otherwise |
| **Discover → Popular** | Popular titles on the services |
| **Discover → Top rated** | Everything available that you haven't seen, best rated first (TMDB score weighted by vote count) |
| **Discover → New episodes** | Series with episodes aired in the last ~3 weeks |
| **Watchlist** | Titles you bookmarked 🔖 |
| **Seen** | Your history, sorted by your rating |
| **Status** | Sync state, "Sync now", stats |

Tap a poster to open its details. From there you can mark it seen, add it to the watchlist, or rate it 1–10 (rating a title also marks it seen). You can filter by service, movie or series, genre, and title search. "Hide obscure" removes titles with no poster and almost no votes.

You can add the app to your phone's home screen (Share → *Add to Home Screen*), and it then opens full-screen like a native app.

## TMDB API key

1. Create a free account at <https://www.themoviedb.org/>, then go to *Settings → API*.
2. Copy the **API Read Access Token** (the long `eyJ…` one). The short v3 *API key* also works, but you only need one of the two.
3. Provide it as `Tmdb:ApiKey`:
   - **Local dev:** `cd src/MyWatchlist; dotnet user-secrets set "Tmdb:ApiKey" "<token>"`
   - **Env var / Pi:** `Tmdb__ApiKey=<token>`

## Run locally (Windows)

Double-click **`start.cmd`**, or run:

```powershell
.\start.ps1                    # asks for the TMDB token once, saves it in user-secrets, opens the browser
.\start.ps1 -Lan               # also reachable from your phone on the same Wi-Fi
.\start.ps1 -NoHttps           # plain HTTP only
.\start.ps1 -ApiKey "eyJ..."   # replace the stored token
```

The app runs on two ports:

| | Port | From your phone (with `-Lan`) |
|---|---|---|
| HTTP (unencrypted, no warnings) | 5110 | `http://<pc-ip>:5110` |
| HTTPS (self-signed, warns once per device) | 5111 | `https://<pc-ip>:5111` |

On Windows, the firewall has to allow the ports you use from your phone.

The first sync starts about 5 seconds after startup. It builds the baseline catalog with roughly 250 TMDB requests and takes about a minute.

## HTTPS (optional, self-signed)

Every `https://` URL the app listens on uses a **self-signed certificate that the app generates itself**:

- It is valid for `localhost`, the machine name (`<name>` and `<name>.local`) and all current LAN IPv4 addresses, plus anything in `Https:ExtraHostNames`.
- It is stored as `https-cert.pfx` next to the database.
- A new one is created automatically when the IP or host name changes, or when it is close to expiring (it's valid for about 2 years).

Browsers will warn once per device ("connection is not private"). Tap *Advanced → Proceed* (Chrome) or *Show details → visit this website* (Safari). Because the certificate isn't trusted, Android won't offer a full "Install app", but *Add to Home screen* still works.

HTTP and HTTPS work side by side. Set `Https__RedirectHttp=true` to force everyone onto HTTPS, or `Https__Enabled=false` (with only `http://` URLs) to turn HTTPS off.

## Configuration (`appsettings.json`, or env vars like `Catalog__SyncIntervalHours=12`)

| Key | Default | Meaning |
|---|---|---|
| `Tmdb:Region` | `DE` | Country for availability |
| `Tmdb:Language` | `en-US` | Language for titles and overviews (e.g. `de-DE`) |
| `Catalog:Providers` | Prime (9, 2100), HBO Max (1899) | TMDB watch-provider IDs. Add more services here |
| `Catalog:SyncIntervalHours` | 6 | Automatic sync interval |
| `Catalog:PagesPerFeed` / `BaselinePagesPerFeed` | 5 / 25 | Pages of 20 titles per feed, for normal and first syncs |
| `Catalog:NewArrivalDays` | 30 | How long a title counts as "new" |
| `Backup:Enabled` / `Hour` / `Keep` / `Folder` | `true` / `3` / `14` / empty | Nightly database backup at that local hour, keeping that many copies, in `backups` next to the database unless a folder is given |
| `SyncApi:Token` / `SyncApi:ShareTmdbKey` | empty / `true` | Optional shared secret for the sync API; whether the app gets the TMDB key from the server |
| `ConnectionStrings:Default` | `Data Source=App_Data/mywatchlist.db` | SQLite file (relative to the app folder) |

## How "new" works

TMDB doesn't record *when* a title was added to a service. The app works around this:

- It regularly samples each service's catalog: newest releases, recently airing series, and popular titles.
- The first sync for each service is the **baseline**.
- Any title that appears for a service after the baseline counts as **new on service**.

This catches real additions well, but it isn't perfect. An older title that suddenly becomes popular can also show up as "new", because it enters the sampled pages for the first time.

## Deploy to a Raspberry Pi

Tested setup: Raspberry Pi 4, 64-bit Raspberry Pi OS, hostname `raspi`.

### Option A (recommended): build from git on the Pi

**One-time setup.** This installs the .NET 11 SDK system-wide, creates the service user, folders and systemd service, then builds and starts the server.

```bash
git clone <your-repo-url> ~/MyWatchlist
cd ~/MyWatchlist
sudo bash deploy/pi-setup.sh
sudo nano /etc/mywatchlist.env          # Tmdb__ApiKey=eyJ...   (optional: SyncApi__Token=...)
sudo systemctl restart mywatchlist
```

**Every update** (run as your normal user):

```bash
cd ~/MyWatchlist && bash deploy/pi-update.sh
```

`pi-update.sh` does three things:
1. `git pull`
2. Builds only the server, self-contained for `linux-arm64` (about 1–2 minutes on a Pi 4). If the build fails, the running version stays untouched.
3. Swaps the new version into `/opt/mywatchlist` and restarts the service. The service is only down for a few seconds.

The Android app can't be built on the Pi (the Android tools don't run on ARM Linux), so build it on the PC.

For a private GitHub repo, give the Pi read access with a **deploy key**:
1. On the Pi, run `ssh-keygen -t ed25519`.
2. Add `~/.ssh/id_ed25519.pub` to the repo under *Settings → Deploy keys* (read-only).
3. Clone with the `git@github.com:...` URL.

### Option B: build on the PC and copy

This works without git on the Pi; the Pi only needs `libicu`.

```powershell
./deploy/publish-pi.ps1 -Target <user>@raspi.local
```

Then run `sudo bash ~/mywatchlist-upload/install.sh` on the Pi. For 32-bit Raspberry Pi OS, use `-Runtime linux-arm`.

### Either way

The server listens on **`http://raspi.local:5000`** (unencrypted) and **`https://raspi.local:5001`** (self-signed). The Android app uses `http://raspi.local:5000` by default. The database, certificate and APK downloads live in `/var/lib/mywatchlist/`, and updates keep them.

To see the logs:

```bash
journalctl -u mywatchlist -f
```

> Note: there's no login. Keep the app on your home network, or put it behind a reverse proxy with auth / Tailscale if you want access from outside.

### Backups

Every night at 3:00 the server copies its database to **`/var/lib/mywatchlist/backups/`** (`mywatchlist-2026-12-03_0300.db`, the newest 14 are kept), and right after startup if the last copy is older than a day. The Status page shows the latest one. The copy is made with SQLite's backup API, so it's consistent even while the server is writing. Settings: `Backup:*` above.

The SD card is the weak spot, so now and then copy the backups somewhere else, e.g. from the PC:

```powershell
scp -r pi@raspi.local:/var/lib/mywatchlist/backups .\mywatchlist-backups
```

To restore one:

```bash
sudo systemctl stop mywatchlist
cd /var/lib/mywatchlist
sudo mv mywatchlist.db mywatchlist.db.broken && sudo rm -f mywatchlist.db-wal mywatchlist.db-shm
sudo cp backups/mywatchlist-2026-12-03_0300.db mywatchlist.db && sudo chown mywatchlist:mywatchlist mywatchlist.db
sudo systemctl start mywatchlist
```

The phones keep their own copy of watchlist, seen and ratings. At their next sync they notice that the server went back in time and send all of it again; newer data wins per part (watchlist, seen, rating), so changes made after the backup come back from the phones. Open the app on each phone once after a restore.

## Android app

`src/MyWatchlist.App` is a .NET MAUI Blazor Hybrid app with the same UI as the website. It has its own database on the phone and loads the catalog directly from TMDB, so it also works away from home.

**Build and install:**

```powershell
./deploy/publish-android.ps1                              # build APK, offer it on the local server
./deploy/publish-android.ps1 -Target pi@raspi.local # ...and on the Pi
```

Then on the phone, open the website → **Status → "📱 Install the Android app (APK)"**. Android asks once to allow installing apps from your browser. The APK is signed with the .NET debug key, which is fine for installing it yourself (sideloading), but not for the Play Store.

**First start (at home):** the app is preset to the Raspberry Pi at **`http://raspi.local:5000`** and syncs on its own as soon as it reaches it. To use another server (e.g. the Windows test server, `http://<pc-ip>:5110`), go to Status → App settings → **Home server** → *Test connection* → *Save*. If `raspi.local` doesn't resolve on a phone, enter the Pi's IP address instead. The app then takes over the TMDB key, the catalog and all watchlist/seen/ratings from the server; nothing else needs to be typed. Without a home server, paste the TMDB "API Read Access Token" under *TMDB* instead.

**How syncing works:**

- **At home** (server reachable): on app start, when the app comes back to the foreground, when Wi-Fi connects, a few seconds after each of your own changes, and with *Status → Home server → Sync now*.
  - Watchlist, seen and ratings go both ways. If the same title was changed on two devices, the newer change wins.
  - The catalog, including "new on service", comes from the server.
- **Away:** the app works with its own copy. It refreshes the catalog directly from TMDB (at most every 12 h) and keeps your changes until it reaches the server again. The Status page shows "🏠 Not at home".
- The app talks to the server over plain **http**, since the server's https certificate is self-signed. Use the http port.

Requirements for building: .NET 11 SDK with the MAUI Android workload (comes with Visual Studio 2026). Everything targets .NET 11: the app `net11.0-android`, the website and Pi build `net11.0`.

## Development

### Projects

| Project | What it contains |
|---|---|
| `src/MyWatchlist.Core` | Data model + migrations, TMDB client, catalog queries, TMDB sync, sync contracts and the "newest wins" merge. Shared by website and app |
| `src/MyWatchlist.UI` | The Blazor UI as a Razor class library: pages, components, `app.css`, `app.js`. Shared by website and app |
| `src/MyWatchlist` | The website / home server: host page, HTTPS, background TMDB sync, sync API, APK download |
| `src/MyWatchlist.App` | The Android app (MAUI Blazor Hybrid): local SQLite, settings page, TMDB refresh, home sync (`HomeSyncClient`) |
| `src/MyWatchlist.Tests` | Tests for sync merging, catalog queries and rules (SQLite in memory): `dotnet test src/MyWatchlist.Tests` |

- Schema changes: `dotnet ef migrations add <Name> -p src/MyWatchlist.Core -s src/MyWatchlist -o Data/Migrations` (the tool is in `dotnet-tools.json`, so run `dotnet tool restore` first). Migrations are applied automatically on startup.

### Sync API (for the Android app)

The server offers a small JSON API under `/api/sync`. Titles are matched by TMDB id + type.

| Endpoint | Purpose |
|---|---|
| `GET /api/sync/info` | Server time, region/language, services and (if `SyncApi:ShareTmdbKey`) the TMDB key |
| `POST /api/sync/personal` | Send `{ since, changes[] }` with watchlist/seen/rating changes; get back everything changed on the server since `since` plus the next cursor. The newest change (by `UpdatedAtUtc`) wins |
| `GET /api/sync/catalog?since=&afterId=&take=` | Catalog titles with availability ("new on service" info), changed since a cursor, in pages (`hasMore`, `nextSince`, `nextAfterId`) |

Set `SyncApi:Token` (env `SyncApi__Token`) to require an `X-Sync-Token` header. Without it, anyone on your network can use the API, just like the website, and `/info` hands out the TMDB key (turn that off with `SyncApi:ShareTmdbKey=false`).

App and server only sync with the same data format (`SyncProtocol.Version`, sent as `X-Sync-Protocol` and in `/info`): an older app or server would reset fields it doesn't know. If they differ, the app shows which one to update and keeps its changes; the server answers `426` to personal sync from other versions. Bump the version whenever a synced field is added.

---
[Privacy policy](PRIVACY.md) of the Android app.

This product uses the TMDB API but is not endorsed or certified by TMDB. Streaming availability data provided by JustWatch.
