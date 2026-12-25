# Publishing from a script or an AI: `gldev`

`gldev` does from a terminal what the launcher's developer section does in a window: games, their
pages, pictures, devlog, versions and builds, published ones included. `gldev mcp` offers the same
commands to an AI assistant. It does not compile a game: give it the finished folder.

Implemented in `src/GameLauncher.DevTool`. Featuring a game is not in it, because that belongs to
the operator and no token can do it.

---

## 1. Install

Build one file per system. It needs no .NET on the machine that runs it:

```powershell
dotnet publish src/GameLauncher.DevTool -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -o dist/gldev-win-x64
```

For Linux, `-r linux-x64`. Keep every file of the output together: `launcher.config.json` holds the
server's address, and the copy in this repository says `localhost`. **Put your own `apiBaseUrl` in it
before handing the tool out.** `--server` or `GLDEV_SERVER` replaces it for one run. An address that is
not this machine has to be `https`.

Put the folder on `PATH`, or use the full path of the program wherever this page says `gldev`.

The server needs migrations 0012 and 0013. The launcher hides the token page against an older one.

## 2. Create a token

In the launcher: **Publish → Developer tokens → New token**.

| Preset | What it may do | Good for |
|---|---|---|
| Drafts only | See your games, upload builds to drafts | An AI you are trying out. You press Publish yourself |
| Publish builds | The same, and publish or withdraw versions | Your usual releases |
| Page contents | Texts, pictures and devlog, no builds | Somebody who looks after the page |
| Everything | All ten permissions, deleting included | Yourself, for a short time |

Then choose the games and how long it lasts. Take the least that does the job: a token for one game,
drafts only, cannot harm the others whatever goes wrong.

| Permission | Covers |
|---|---|
| `read` | Your games, drafts, versions, builds and space used. Always included |
| `profile` | Your public description and picture |
| `games.create` | New games, as drafts. A token limited to some games can then work on those it created |
| `games.edit` | Title, texts, tags, category, date |
| `games.visibility` | Public, unlisted, draft |
| `media` | Pictures and videos, deleting them included |
| `devlog` | Notes, deleting them included |
| `builds.upload` | Draft versions and their builds |
| `versions.publish` | Publish, withdraw, and change what is already published |
| `delete` | Builds, versions and whole games |

The token is shown once. Changing your password revokes them all.

Save it on the machine that will use it. This asks for it without showing it:

```powershell
gldev login
```

It is kept in your user's own application data folder. On a build server set
`GLDEV_TOKEN` instead. There is no option that takes the token, because a command line ends up in
histories and logs. **Do not paste it into a chat with an AI**: the AI does not need to see it.

## 3. Describe the game once

`gldev.json`, beside the game's project. It holds no secret and can be committed:

```json
{
  "game": "my-game",
  "directory": "Build/Windows",
  "executable": "MyGame.exe",
  "platform": "windows"
}
```

`game` is the slug on the product's page. Paths are relative to this file. `architecture` and
`launchArgs` are optional. `gldev init` writes it for you. Commands read the one in the current
directory, or the one given with `--config`; an option on the command line wins over the file.

## 4. Everyday commands

| Command | What it does |
|---|---|
| `gldev check` | Looks for mistakes in the folder. Uploads nothing |
| `gldev publish --version 1.2.0 --notes "..."` | Checks, uploads, leaves a **draft** |
| `gldev version publish --version 1.2.0` | Lets players have it |
| `gldev publish --version 1.2.0 --go-live` | Both at once |
| `gldev publish --version 1.2.0 --replace` | Puts a new build in the place of that version's |
| `gldev status` | What players get now, what is a draft, what the token may do |
| `gldev rollback` | Withdraws the version players are getting |

`gldev help` lists the rest (`profile`, `game`, `media`, `notes`, `version`, `build`), and
`gldev <command> --help` its options and the permission it takes.

**`check`** refuses a folder that would not work: no executable, an Unreal build without its `.pak`,
`.ucas` or `.utoc` files, a Unity build without `_Data`. It warns about debug symbols (`.pdb`),
folders the engine says not to ship, and files that often hold passwords. `publish` runs it first and
stops on an error unless told `--ignore-problems`.

**Replacing** has no gap: the new build takes the old one's place when its upload is complete, and an
upload that fails leaves the old one there. On a published version it needs `versions.publish`.

**Rolling back** withdraws a version. PCs that have it go back to the version before. **Android phones
that already updated cannot**: they need a new version with a higher `versionCode`. Players offline
keep what they have until they connect.

**There are no test channels.** `--stage beta` is a label. A published version reaches everyone who
can see the game.

### In a script

`--json` prints one JSON answer on stdout. Without `--yes`, a command that players would notice or
that cannot be undone asks first, and fails with 8 when there is nobody to ask.

| Exit code | Meaning |
|---|---|
| 0 | Done |
| 1 | Unexpected error |
| 2 | Wrong command or option |
| 3 | No valid token: missing, expired or revoked |
| 4 | The token or the account may not do this |
| 5 | Not found, or not one of the token's games |
| 6 | The server refused it |
| 7 | `check` found an error in the build |
| 8 | Needs a yes |
| 9 | Server not reachable |
| 130 | Cancelled |

## 5. Connect an AI

The server speaks MCP over stdin and stdout, on your machine. Run `gldev login` first.

Claude Code, for the project you are in:

```powershell
claude mcp add game-launcher -- gldev mcp --config C:\path\to\gldev.json
```

Any other client that takes a list of servers, Claude Desktop included:

```json
{
  "mcpServers": {
    "game-launcher": {
      "command": "C:\\Tools\\gldev\\gldev.exe",
      "args": ["mcp", "--config", "C:\\path\\to\\gldev.json"]
    }
  }
}
```

The AI sees only the tools the token's permissions allow. Tools have the commands' names with an
underscore: `check`, `publish`, `version_publish`, `media_add`. A long upload answers with a job, and
`job_status` says when it is done.

### What protects you, and what only helps

- **The token's permissions are the guarantee.** The server enforces them whatever the AI does. A
  token without `versions.publish` cannot publish.
- **The two steps are a help, not a guarantee.** Publishing, changing visibility and deleting answer
  first with what will happen and a value to send back. The AI is told to show it to you and wait for
  your yes. Nothing can prove that it did: an AI that ignores its instructions could send the value
  back by itself.
- An AI that can run commands on your computer can also run `gldev --yes`, with the same token.

So if you want to be the one who publishes, use **Drafts only** and press Publish in the launcher.
Everything done with a token is recorded on the server with the token's name.

## 6. Examples

### A new game from zero

Token: `games.create`, `media`, `devlog`, `builds.upload`, `versions.publish`, `games.visibility`.

```powershell
gldev game create --title "My Game" --summary "One line about it" --tags adventure
gldev init --game my-game --directory Build/Windows --executable MyGame.exe
gldev media add --kind cover --file art/cover.png --alt "The hero at the gate"
gldev check
gldev publish --version 1.0.0 --notes "First release"
gldev version publish --version 1.0.0
gldev game visibility --to public
```

Until the last line only you see it. Look at the page in the launcher before running it.

### An update

```powershell
gldev publish --version 1.1.0 --notes-file CHANGES.md
gldev status
gldev version publish --version 1.1.0
```

Only the files that changed are uploaded.

### A page

Token: **Page contents**. On a public game these are visible at once, except a new note, which is a draft:

```powershell
gldev game edit --summary "Now with two worlds"
gldev media add --kind screenshot --file art/world2.png
gldev notes add --title "The second world" --body-file notes/world2.md
```

### Asking an AI

To paste in the chat of the game's project, once the MCP server is connected. This one is for Ice
Skating; change the name and the version:

```text
Voglio distribuire una nuova versione di Ice Skating con gli strumenti "game-launcher".

1. Usa status per vedere che cosa hanno adesso i giocatori, e dimmelo.
2. Costruisci il gioco con lo script di build del progetto. Se fallisce, fermati.
3. Usa check sulla cartella finita. Se segnala un problema, spiegamelo e fermati.
4. Proponimi il numero di versione e le note per i giocatori, e aspetta il mio ok.
5. Usa publish. Deve restare una bozza: non pubblicarla.
6. Dimmi che cosa hai caricato e quanto pesa. Poi aspetta.

Pubblica solo se te lo chiedo dopo aver letto il punto 6. In quel caso chiama version_publish, fammi
leggere quello che risponde, e conferma solo dopo il mio sì.
Non chiedermi il token e non cercarlo: se manca, dimmi di eseguire "gldev login".
```

## 7. When it says no

| It says | What to do |
|---|---|
| No token | `gldev login`, or set `GLDEV_TOKEN` |
| The token is not valid | It expired or was revoked. Create another |
| The token lacks a scope | Create one with that permission. A token cannot be changed |
| Not found, and the game exists | The token is limited to other games |
| A platform the version already has | `--replace`, or a new version |

## How it is built

- **No second upload.** Packaging, negotiation, resuming and publishing are `DirectoryBuildPackager`,
  `BuildPublisher` and `IPublishingApi`, the ones the launcher uses. Only `IAccessTokenSource` differs:
  a session for the launcher, the token here.
- **One catalogue.** `OperationCatalogue` lists every operation once, with its options, its permissions
  and what it will change. The command line and the MCP server both read it, so neither can have a
  command the other lacks.
- **A confirmation** is random, lasts 15 minutes, works once, and is bound to the operation, its
  arguments and the text shown. If what would happen has changed meanwhile, it is refused and the new
  text is shown.
- **Logs go to stderr**, never with the token. Under `mcp`, stdout belongs to the protocol.

## What is not implemented

- Compiling a game, featuring one, and test channels.
- Managing tokens: that takes the password's session, in the launcher.
- Downloading `gldev` from the launcher or the website. It is built by hand for now.

## Related documents

- [publishing.md](publishing.md): packaging and the upload protocol
- Backend, [developer-tokens.md](../../Custom-Game-Launcher-Backend/Documentation/developer-tokens.md): what the server enforces
