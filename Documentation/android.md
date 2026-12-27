# The Android launcher

A player's launcher: library, Explore, developers, install, update, play. Publishing stays on the
desktop, which uploads the APKs ([publishing.md](publishing.md)).

## Two projects

| Project | What it holds |
|---|---|
| `GameLauncher.Mobile` | Views, styles, `MobileViewLocator` and `MobileApp`, the composition root. Plain .NET, in the solution, so its pages are built and laid out by `GameLauncher.Mobile.Tests` like the desktop's |
| `GameLauncher.Android` | What only a phone can do: the installer, the keystore, the notification, the video view, the activity. `net10.0-android`, **outside** the solution because it needs a workload, an SDK and a JDK |

The view models are the desktop's own, in `GameLauncher.UI`.

## Installing a game

`ApkInstallationService` (Infrastructure, tested without a phone) replaces the desktop's
installation service. A build is one `.apk`, and the order is chosen so that nothing is downloaded
that Android would refuse at the end:

1. **What is on the phone already.** The declared package, version code and signer are compared
   with what is installed. The same version is recorded without a download; another signer, a newer
   version or an Android too old is said at once.
2. **Wi-Fi.** Mobile data is refused unless the setting allows it.
3. **Space**, three times the APK: ours, the installer's copy, the installed one.
4. **Download**, resumable, through the same `BlobFetcher` and staging as the desktop.
5. **Compare** the file with what its publisher declared.
6. **Hand it to Android**, which asks the user. The row says `Installed` only after Android does.

Android replaces an application completely or not at all, so a declined update leaves the old
version playable, and the APK is kept for another try.

`DevicePackages` speaks to `PackageInstaller`. Three things about it are not obvious:

- **Android opens no screen from the background.** A confirmation that arrives while the launcher
  is not in front is held, a notification says the game is ready, and the screen opens on return.
- **An update of a game this launcher installed asks nothing** on Android 12 and later.
- **Play Protect may offer to scan** a package it has never seen. That screen is the user's.

Permission to install applications is explained by the launcher first, on the first install only.
The install carries on by itself when the user comes back having granted it.

A foreground service keeps a download alive while the screen is off. It does nothing itself.

Progress reaches the page through `PacedProgress`: one report waiting at most, and a rest after
each. Posting every buffer froze the launcher until Android offered to close it.

## The session

Encrypted with AES-GCM under a key in the phone's keystore (`KeystoreTokenStore`), and excluded
from backups, because that key does not leave the phone.

## Building

```bash
dotnet workload install android
dotnet build src/GameLauncher.Android -c Release
```

A `Debug` APK installed with `adb` needs `-p:EmbedAssembliesIntoApk=true`, or it opens and closes
at once: by default the assemblies are pushed separately by an IDE.

Against a server on this PC, `adb reverse tcp:8080 tcp:8080` (and `8081` for the files) makes the
phone's `localhost` this machine. Video is the one thing Android will not play over plain HTTP
from anywhere else.

The signed release is `scripts/package-android.sh` (DISTRIBUTING.md §4). CI runs that same script
with a key that lives as long as the job.

## The launcher updating itself

The same signed release document as the desktop's, with `"platform":"android"` and
`"arch":"arm64"`, and the APK as the artifact. `ApkUpdateInstaller` refuses a package that is not
this launcher. There is no swap and no rollback of ours: Android does both.
