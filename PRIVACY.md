# MyWatchlist – Privacy Policy

Effective date: 1 December 2026

This policy covers the Android app "Watchlist" (package de.stephandev.mywatchlist) and its optional self-hosted home server.

## Summary

The developer of this app collects no personal data and receives none: there is no account, no advertising, no analytics and no crash reporting.

- Your watchlist, "seen" marks and ratings are stored on your device.
- If you set up your own home server, the app also stores them there, on hardware you control.
- To show movies and series, the app loads public catalog data from The Movie Database (TMDB).
- Nothing is sold or shared for advertising or tracking.

## Data the app stores

All of this stays in the app's private storage on your phone, unless you set up a home server.

| Data | Stored on | Sent to |
| --- | --- | --- |
| Watchlist, "seen" marks and date, your 1–10 ratings | Your phone | Your home server, if you set one up |
| Catalog of titles (names, posters, release dates, ratings, availability) | Your phone | Nobody (it comes from TMDB or your home server) |
| Settings: TMDB access token, home server address, optional sync token, region, language | Your phone | TMDB token only to TMDB; sync token only to your home server |

The app collects no name, email address, contacts, location, photos, device identifiers or advertising ID.

## Connections the app makes

The app connects to exactly two places.

1. **The Movie Database (TMDB).** The app requests lists of movies and series available on Prime Video and HBO Max (`api.themoviedb.org`) and loads poster images (`image.tmdb.org`). These requests contain your TMDB access token, the chosen region and language, and no personal data. TMDB receives your IP address like any web server; see [TMDB's privacy policy](https://www.themoviedb.org/privacy-policy). Streaming availability data is provided by JustWatch via TMDB.
2. **Your own home server (optional).** If you enter a server address, the app exchanges your watchlist, "seen" marks and ratings with that server and downloads its catalog. The server is software you run yourself, for example on a Raspberry Pi; the developer does not operate it and has no access to it. This connection uses plain HTTP inside your local network and is not encrypted. If the server shares a TMDB access token, the app saves it in its settings.

Links such as "TMDB page" or "Where to watch" open in your browser, outside the app.

## Permissions

| Permission | Why |
| --- | --- |
| Internet | Load the catalog from TMDB and sync with your home server |
| Network state | Notice when you join Wi-Fi, to sync with your home server |
| Local network ("Nearby devices", Android 17 and newer) | Reach your own home server on your Wi-Fi; asked once, only used for syncing |

The app does not access your location, camera, microphone, contacts, files or photos.

## Backup, retention and deletion

- **Backup:** if Android backup is turned on for your Google account, Android may include the app's data (watchlist, ratings, settings including the TMDB access token) in that backup. This is handled by Google under your account settings; the developer has no access to it.
- **Retention:** data stays on your phone until you delete it. On a home server it stays until you, as its operator, delete it.
- **Deletion:** clear the app's storage in Android's app settings, or uninstall the app. This removes all data on the phone. Data on your home server is deleted by removing it there.

## Children, changes and contact

- **Children:** the app is not directed at children under 13 and does not knowingly collect data from them.
- **Changes:** if this policy changes, the new version is published at this address with a new date at the top.
- **Contact:** questions about this policy go to the developer at stephan.dev@tutamail.com.

This product uses the TMDB API but is not endorsed or certified by TMDB.
