# Custom Game Launcher

**An open-source, self-hosted game launcher for indie developers: your games, your server, your name on it. For Windows,
Linux and Android, made with .NET 10 and Avalonia, with a C++ and PostgreSQL backend.**

You have a build and a handful of testers. Instead of zip files on Discord and Drive links, they open a launcher: they
find your game, install it, and get every update by downloading only what changed.

![Browsing the catalog, opening a game and installing it until the Play button appears](Documentation/images/tour.gif)

*Browse, open, install, play.*

## Try it

| I want to | Start here |
|---|---|
| **See one in use** | [Spaghetti Launcher](https://www.luigipennisi.dev/launcher), the author's own copy, with real games |
| **Run it on my PC** | [Quick start](#quick-start): two repositories, a few commands |
| **Give one to my players** | [DISTRIBUTING.md](DISTRIBUTING.md): server, name and logo, signing key, releases, step by step |
| **Change the code** | [CONTRIBUTING.md](CONTRIBUTING.md): the system in five minutes, the tests, the traps |

## Screenshots

| | |
|---|---|
| ![The catalog, with recent games on top and every game below](Documentation/images/explore.jpg) | ![A game's page with its Play button, texts and screenshots](Documentation/images/game-page.jpg) |
| ![The library, with installed games and one waiting for an update](Documentation/images/library.jpg) | ![The developer's page: versions, builds and the form to publish](Documentation/images/publish.jpg) |
| ![Developer tokens, each with its permissions and expiry date](Documentation/images/developer-tokens.jpg) | ![The Android launcher: catalog, library and a game's page](Documentation/images/android.jpg) |

*These are the launcher's real pages, filled with a demonstration catalog. [Ice
Skating](https://github.com/Ruy41321/IceSkating) is a real game by the same author; the other games are invented.*

**Status:** complete and in use. Every feature listed here is implemented, in the launcher and in the server.

## What it does

**For players**

- **Explore and library**: search, categories, featured games, developers' pages, screenshots and trailers.
- **Small updates**: only changed files are downloaded, and an interrupted download resumes where it stopped.
- **Offline**: installed games start with no network at all.
- **Their own settings**: launch options per game, dark or light theme, English, Italian and French.
- **On Android too**: the same library and catalog, for games published as APKs. Publishing stays on the desktop.

**For developers**

- **Publish from the launcher**: choose a folder, write the notes, press a button. Drafts stay private until you say so.
- **A page for every game**: covers, screenshots, videos and a devlog.
- **`gldev`**: the same operations from a terminal, a build server or an AI assistant.

**For whoever runs it**

- **One JSON file to rebrand it**: name, server address, colour and logo.
- **Updates of the launcher itself**: signed by you, and undone if the new version does not start.
- **Crash reports** that are off until a player turns them on, and redacted before they are written.

## Engineering highlights

**Updates that download only what changed.** Every file is stored by its SHA-256, and a build is a list of paths and
hashes. The server compares the installed list with the new one and answers with a plan. A file that only moved is
copied from the player's own disk, and any old build reaches the newest in one step.
→ [downloads-and-installs.md](Documentation/downloads-and-installs.md)

![Two lists of files and hashes, and the resulting plan: fetch one, keep two, copy one locally, remove one](Documentation/images/delta-update.svg)

**An interruption never leaves a game that only looks installed.** Files are downloaded to a staging area, and take their
final name only when their hash matches. The game is marked as installed last. After a crash it is shown as broken and can
be repaired, and what was already downloaded is still there.
→ [`InstallationService.cs`](src/GameLauncher.Infrastructure/Downloads/InstallationService.cs)

![The five steps of an installation, and where it starts again after an interruption or a crash](Documentation/images/safe-install.svg)

**Self-update that does not trust the server.** Releases are signed with a key that never goes on the server. The
launcher verifies the signature before reading the document, refuses anything not strictly newer, and checks the hash of
what it downloads. If the new version fails to start, the old one comes back.
→ [self-update.md](Documentation/self-update.md), [`GameLauncher.Updater`](src/GameLauncher.Updater)

![A release is signed offline, checked by the launcher, swapped in, and rolled back if it fails](Documentation/images/self-update.svg)

**Publishing that you can hand to an AI.** `gldev` is a command line and an MCP server built on one list of operations.
It works with a token limited to the permissions, games and dates you choose. The server enforces them, so an assistant
with a "Drafts only" token can upload a build but cannot publish it.
→ [developer-tools.md](Documentation/developer-tools.md)

![A person and an AI assistant use the same operations; the server allows or refuses each one by its token](Documentation/images/gldev.svg)

**One set of page logic for PC and phone.** Desktop and Android have their own views but share the view models, the API
client and the download code. The phone replaces only what Android does differently: installing APKs, storing the
session, notifications.
→ [android.md](Documentation/android.md)

**A server that can move.** The launcher can ask a separate registry where its server is. The answer is signed too, so a
new address does not need a new release, and a false one is ignored. It is optional and off by default.
→ [service-discovery.md](Documentation/service-discovery.md)

**Tests on every part.** More than 1,400 automated tests cover the logic, the downloads, the updater, `gldev`, and the
building of every page on desktop and phone.
→ [`tests/`](tests)

## Architecture

```mermaid
flowchart LR
    D["Desktop launcher<br/>Windows, Linux"] -- "HTTPS" --> A["API<br/>C++20, Drogon"]
    P["Android launcher"] -- "HTTPS" --> A
    T["gldev<br/>command line, MCP"] -- "scoped token" --> A
    A --> DB[("PostgreSQL")]
    A -- "stores builds" --> F["File server<br/>nginx"]
    D -- "signed links" --> F
    P -- "signed links" --> F
    D -. "optional: where is the API?" .-> R["Service registry<br/>Go"]
```

| Repository | What it is |
|---|---|
| **Custom-Game-Launcher-Frontend** | This one: desktop and Android launchers, `gldev`, the updater |
| [Custom-Game-Launcher-Backend](https://github.com/Ruy41321/Custom-Game-Launcher-Backend) | API, database and file server, started with Docker Compose |
| [ServiceRegistry](https://github.com/Ruy41321/ServiceRegistry) | Optional: tells launchers where the API is |

| Area | Technology |
|---|---|
| Interface | Avalonia 12, MVVM with CommunityToolkit, LibVLC for video on the desktop |
| Local data | SQLite with Dapper, an image cache on disk |
| Security | ECDSA P-256 signatures, SHA-256 for every file, session in the Android keystore on phones |
| Tests | xUnit, Avalonia Headless, NSubstitute |

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a running
[backend](https://github.com/Ruy41321/Custom-Game-Launcher-Backend#quick-start), which only needs Docker. The launcher
looks for it at `http://localhost:8080`.

```bash
git clone https://github.com/Ruy41321/Custom-Game-Launcher-Frontend.git
cd Custom-Game-Launcher-Frontend
dotnet run --project src/GameLauncher.App
```

Run the tests:

```bash
dotnet test GameLauncher.sln
```

The Android app needs its own workload and is built apart: see [android.md](Documentation/android.md#building).

## Make it yours

Name, server, colours and logo are in [`launcher.config.json`](launcher.config.json):

```json
{
  "appName": "My Studio Launcher",
  "apiBaseUrl": "https://games.mystudio.dev/api/v1/",
  "theme": { "variant": "dark", "accentColor": "#7C5CFF" },
  "branding": { "logoPath": "assets/logo.png" }
}
```

To update your copies you also put your public signing key in the code, on one line.
[DISTRIBUTING.md](DISTRIBUTING.md) covers this and the rest: packages, installer, APK, releases. Adding a language is a
translated file and three short entries, explained
[there too](DISTRIBUTING.md#34-languages-if-you-want-fewer-or-more).

## Where to look

| Folder | Content |
|---|---|
| [`src/GameLauncher.Core`](src/GameLauncher.Core) | Models, rules and translations. No interface, no network |
| [`src/GameLauncher.Infrastructure`](src/GameLauncher.Infrastructure) | API client, downloads, local storage, logs |
| [`src/GameLauncher.UI`](src/GameLauncher.UI) | View models, controls and styles shared by PC and phone |
| [`src/GameLauncher.App`](src/GameLauncher.App) | The desktop launcher and its publishing pages |
| [`src/GameLauncher.Mobile`](src/GameLauncher.Mobile), [`src/GameLauncher.Android`](src/GameLauncher.Android) | The phone's pages, and what only Android can do |
| [`src/GameLauncher.DevTool`](src/GameLauncher.DevTool) | `gldev` |
| [`src/GameLauncher.Updater`](src/GameLauncher.Updater) | The small program that replaces the launcher and can put it back |
| [`tests/`](tests) | One test project for each part |

<details>
<summary><b>Documentation, one page per module</b></summary>

| Document | What it covers |
|---|---|
| [architecture.md](Documentation/architecture.md) | The three projects, the dependency rule, MVVM, start-up, the HTTP clients |
| [authentication-and-session.md](Documentation/authentication-and-session.md) | Sign-in, token rotation, where the session is stored, working offline |
| [catalog-and-artwork.md](Documentation/catalog-and-artwork.md) | Explore, the library, the game page, covers, the image cache, the devlog |
| [downloads-and-installs.md](Documentation/downloads-and-installs.md) | Plan, staging, apply, verification, install states, startup recovery |
| [launching-games.md](Documentation/launching-games.md) | Starting a game, the four refusals, per-game launch options |
| [developer-tools.md](Documentation/developer-tools.md) | `gldev`: publishing from a terminal, a script or an AI assistant |
| [publishing.md](Documentation/publishing.md) | Packaging, resumable upload, server capabilities, the developer dashboard |
| [configuration-and-localization.md](Documentation/configuration-and-localization.md) | `launcher.config.json`, user settings, `.resx`, forking and rebranding |
| [android.md](Documentation/android.md) | The phone's launcher: installing an APK, the session, building and signing it |
| [logging-and-local-state.md](Documentation/logging-and-local-state.md) | What the launcher writes to disk, on Windows and Linux |
| [self-update.md](Documentation/self-update.md) | Checking for a newer launcher, the five rules it holds, and the swap that replaces it |
| [service-discovery.md](Documentation/service-discovery.md) | Asking a registry where the API is, so a moved backend does not need a new release |
| [guided-deployment.md](Documentation/guided-deployment.md) | Addressed to an AI assistant helping somebody deploy: the order, the two silent failures, what never to touch |

</details>

The technical decisions, with their reasons, are in [CLAUDE.md](CLAUDE.md).

## Contributing

Start with [CONTRIBUTING.md](CONTRIBUTING.md). Work happens on `dev`, and the maintainer merges it into `main`. Commits are
small and use prefixes such as `feat:` and `fix:`. Before a push, `dotnet test` and `dotnet format --verify-no-changes`
must pass.

## Credits

- **Luigi Pennisi** ([GitHub](https://github.com/Ruy41321)): author.
- **Claude** (Anthropic's AI), used as a tool for code, tests, documentation and the images on this page.
- **[Avalonia](https://avaloniaui.net)**, **[LibVLC](https://www.videolan.org/vlc/libvlc.html)** by VideoLAN, and the
  **[Archivo](https://github.com/Omnibus-Type/Archivo)** typeface (SIL Open Font License, text
  [beside it](src/GameLauncher.UI/Assets/Fonts/OFL.txt)).

## License

[MIT](LICENSE) © 2026 Luigi Pennisi. The Ice Skating artwork in the screenshots is not covered: all rights reserved.
