# Awais

A small Android app that builds into an installable APK: [`dist/Awais.apk`](dist/Awais.apk).

It is a starter: one screen with a title and a button that counts taps. Replace it with your own app by editing the files in `app/`.

## Install on an Android phone

1. Get `dist/Awais.apk` onto the phone (open this repo in the phone's browser and download the file, or copy it over by cable, Drive, etc.).
2. Open the downloaded file. If Android asks, allow your browser / file manager to **install unknown apps**.
3. The APK is signed with a debug key rather than a Play Store key, so Google Play Protect may say the app is from an unknown developer. Choose **Install anyway**.

Requires Android 8.0 (API 26) or newer.

## Rebuild the APK

On Ubuntu/Debian:

```bash
sudo apt install aapt apksigner zipalign dalvik-exchange default-jdk-headless zip curl
./build.sh
```

The script compiles `app/`, packages and signs it, and writes `dist/Awais.apk`. The first run downloads the Android API 34 framework jar (about 130 MB, checked against a pinned SHA-256) into `~/.cache/awais-android/`.

## Layout

| Path | What it is |
| --- | --- |
| `app/AndroidManifest.xml` | App id (`com.awais.app`), launcher activity |
| `app/java/com/awais/app/MainActivity.java` | The screen |
| `app/res/` | Strings, colours, launcher icon |
| `build.sh` | Builds and signs the APK |
| `dist/Awais.apk` | The built APK |

## Signing key

The first build creates a debug key in `keystore/debug.jks` (git-ignored). Android only installs an update over an existing app when both APKs have the same signing key, so keep that folder if you want later builds to update in place. If you build on another machine without it, uninstall the old app from the phone first.

This key is only suitable for sideloading. Publishing to Google Play needs a proper release key.
