# Quai

A fast, minimal file explorer for Windows 10/11, designed to replace Windows Explorer: keyboard first, calm, with the same visual identity as Terminus. Free, no telemetry, no account, no ads.

> **Version 0.3.0.** See the [requirements](docs/BRIEF.md), the [architecture](docs/ARCHITECTURE.md), the [design](docs/DESIGN.md), the [parity with Explorer](docs/PARITY.md), the [performance measurements](docs/PERF.md) and the [changelog](CHANGELOG.md). Twelve languages are built in (Settings → Language).

## Features

- **Four themes**: Vice City (Terminus identity, blue-purple night and pink), System (follows Windows), Light, Dark (a true neutral dark mode, not a darkened Vice City). Settings → Appearance.
- **Run (the Win+R equivalent)**: `Ctrl+Shift+R`, or type anything into the address bar or the palette: folder, program, `shell:startup`, `ms-settings:`, URL, `%APPDATA%` variables. History; `Ctrl+Shift+Enter` runs as administrator (Windows UAC prompt, never automatic).
- **Command palette** `Ctrl+K`: every action; search ignores accents.
- **Quick Look**: `Space` on a file shows it large (images, text, PDF first page, audio, video); arrows browse the folder.
- **Search in subfolders** `Ctrl+E`: in-memory name index, instant results, this folder or the whole drive, wildcards `*` and `?`, and filters: `type:image`, `ext:pdf`, `size:>10mb`, `date:week`, `content:word` (searches inside text files). Nothing is written to disk.
- **Disk usage analysis** (Tools menu or palette): folders by size, the largest files, exact duplicate files (size, then 64 KB, then SHA-256), with a safe "move to Recycle Bin".
- **Select by pattern** (`Num +` / `Num -`, `Num *` inverts), with the selection size in the status bar.
- **Dual pane** `F3` (`Tab` switches pane, `F5`/`F6` copy/move to the other pane), pane comparison, and a **preview pane** `Alt+P`.
- **Bulk rename** (`F2` on several items): find/replace, regular expressions, counter, pattern `{name}` `{n:3}` `{date}`, case, live preview, conflicts detected before anything is written.
- **Undo / redo** `Ctrl+Z` / `Ctrl+Y`: copy, move, rename, create, Recycle Bin (real restore).
- **Safer copies**: queue with progress, speed and time remaining, pause, cancel, conflicts; optional checksum verification; operations interrupted by a crash can be resumed at the next start.
- **Color labels**, **folder sizes**, **grouping** (type, date, size), optional columns (date created, dimensions, attributes), icon zoom (`Ctrl` + wheel), interface size.
- **Back / Forward history**: right-click either button for the list of visited folders.
- **Workspaces** (saved sets of tabs and panes), **custom keyboard shortcuts** (`%APPDATA%\Quai\keys.json`), **portable mode** (create an empty `portable.txt` next to `Quai.exe`: settings then live in a `data` folder beside it).
- **Tools** in the context menu: checksum, symbolic links and junctions, copy path as…, open in Visual Studio Code.
- **Versions and updates**: a discreet badge next to Settings when a new release is out; a window lists every release with its download size and notes, shows a progress bar, and can install any older version too. See [Updates](#updates).
- Clickable, editable breadcrumb, tabs restored at startup, sidebar (Favorites, Recent, OneDrive, Recycle Bin, Network, drives with free space). Everything opens inside Quai: the Recycle Bin, the Network, `shell:` places and shortcuts to folders never open a Windows Explorer window.
- Details / List / Icons views (thumbnails), sorting and columns, selection by keyboard, mouse and rectangle.
- Right-click menu completed by the native Windows entries (7-Zip, Git…), New ▸ (Windows file types), ZIP / extract, shortcut, Terminal.
- Paths longer than 260 characters, Unicode names, Windows reserved names refused cleanly. Permanent deletion only with `Shift+Del` + confirmation.

## Shortcuts

| | |
|---|---|
| `Ctrl+K` | Command palette |
| `Ctrl+Shift+R` | Run… |
| `Ctrl+E` | Search in subfolders |
| `Space` | Quick Look |
| `Ctrl+L` / `Alt+D` / `F4` | Edit the path |
| `Ctrl+T` / `Ctrl+W` / `Ctrl+Tab` | New tab / close / next (`Shift`: previous) |
| `Ctrl+N` | New window |
| `Alt+←` / `Alt+→` / `Alt+↑` / `Backspace` | Back / forward / parent folder |
| `Enter` / `Alt+Enter` | Open / properties |
| `Ctrl+C` `Ctrl+X` `Ctrl+V` | Copy / cut / paste |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo |
| `F2` | Rename (bulk when several items) |
| `Del` / `Shift+Del` | Recycle Bin / permanent deletion (confirmed) |
| `Ctrl+Shift+N` | New folder |
| `Ctrl+Shift+C` | Copy path |
| `Ctrl+A` / `Esc` | Select all / deselect |
| `Num +` / `Num -` / `Num *` | Select by pattern / deselect by pattern / invert |
| `Ctrl+1` `Ctrl+2` `Ctrl+3` | Details / List / Icons view |
| `Ctrl+=` `Ctrl+-` `Ctrl+0` | Icon zoom in / out / reset |
| `Ctrl+H` | Hidden files |
| `Ctrl+F` | Filter the folder |
| `Ctrl+B` | Sidebar |
| `F3` / `Tab` / `F5` `F6` | Dual pane / switch pane / copy, move to the other pane |
| `Alt+P` | Preview pane |
| `F5` | Refresh (outside dual pane) |

## Install

Download **`Quai.exe`** from the [Releases](https://github.com/Skyarz31/quai/releases) page and double-click it. Nothing to install.

It is a tiny launcher (15 KB). The first time, it downloads Quai with a progress bar (about 26 MB; about 230 MB on a PC without the *.NET 8 Desktop Runtime*, because it then fetches the edition that carries its own .NET), checks its SHA-256, and starts it. After that it starts Quai instantly. Quai is kept in `%LOCALAPPDATA%\Quai\app`; delete that folder to remove it. The launcher writes nothing else: no registry, no shortcut, no administrator rights.

Quai then updates itself from the Versions window (checked, never silent). To run Quai from a folder of your choice instead, download `Quai-app.exe` (needs the .NET 8 Desktop Runtime, fastest startup) or `Quai-app-autonome.exe` (no prerequisite, slower start) from the same page.

Windows SmartScreen may warn: the executable is not signed. Each release publishes `SHA256SUMS.txt` so you can verify your download.

### Options that change the registry (all off by default, reversible, no administrator rights)

- **Start with Windows**: value `Quai` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- **Open folders with Quai**: verb `Quai` set as the default action of `HKCU\Software\Classes\Directory\shell` and `Drive\shell`. The original value is backed up (`HKCU\Software\Quai\DefaultHandlerBackup`) and restored when turned off. Win+E, the desktop and the taskbar stay with Windows Explorer; Quai never touches `explorer.exe`.
- `Quai.exe --cleanup` removes both options in one command.

Data: `%APPDATA%\Quai\settings.json`, `labels.json`, `keys.json` (delete them to reset everything).

## Updates

Quai can tell you when a new version is out, and lets you install any published version, older ones included.

- **What it does**: at most once every 12 hours it asks `api.github.com` for the public list of this repository's releases (one anonymous request, no identifier, nothing else is sent). Only stable releases count; drafts and pre-releases are ignored. You can turn it off in Settings → Updates and still check by hand in the Versions window.
- **Nothing is installed without your click.** The Versions window shows each release with its date, the size you would download, and its notes (in your language when a translation is published, in English otherwise).
- **Verification**: the download must come from a GitHub host over HTTPS, match the published size and SHA-256 (the release asset digest or `SHA256SUMS.txt`), be a Windows program, and report the version it is supposed to be. Otherwise nothing is replaced.
- **Rollback**: the running exe is renamed to `Quai.exe.old`, the new one takes its place, Quai restarts, and the `.old` file is deleted at the next start. Your settings are untouched.
- **No elevation**: if Quai sits in a folder you cannot write to, it says so instead of asking for administrator rights.
- **Scripting**: `Quai.exe --install-version 0.2.0 [--no-restart] [--out result.txt]` installs a published version without opening a window.

## Build

```powershell
dotnet build src/Quai/Quai.csproj -c Release
dotnet test tests/Quai.Tests/Quai.Tests.csproj
dotnet publish src/Quai/Quai.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o pub-fd
```

Measurements: `Quai.exe --bench <folder>` (see [PERF](docs/PERF.md)).

### Translations

The source text is English and is its own key: `Tr("Open")`. Translations live in `src/Quai/Locales/<lang>.json` (12 languages); a unit test fails when a string has no French entry, and checks the placeholders of every language. A language may be partial: missing texts show in English. To add a language, add `Locales/xx.json`, one line in `Loc.Languages`, and a `release-notes/<version>/xx.md` file per release.

### Releasing

Release notes live in `release-notes/<version>/en.md` (and one file per language). `tools/Build-Release.ps1` publishes both executables and produces `SHA256SUMS.txt` and `release-notes.json` (`{"en": "…", "fr": "…"}`), which the in-app Versions window reads. The GitHub release body and `CHANGELOG.md` are in English.

## License

MIT
