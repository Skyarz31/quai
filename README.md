# Quai

A fast, minimal file explorer for Windows 10/11, designed to replace Windows Explorer: keyboard first, calm, with the same visual identity as Terminus. Free, no telemetry, no account, no ads.

> **Latest release: [see the Releases page](https://github.com/Skyarz31/quai/releases/latest).** See the [requirements](docs/BRIEF.md), the [architecture](docs/ARCHITECTURE.md), the [design](docs/DESIGN.md), the [parity with Explorer](docs/PARITY.md), the [performance measurements](docs/PERF.md) and the [changelog](CHANGELOG.md). Twelve languages are built in (Settings → Language).

## Features

- **Four themes**: Vice City (Terminus identity: the blue #395FCE and pink #FF8395 of the GTA VI logo on a deep navy, flat, not neon), System (follows Windows), Light, Dark (a true neutral dark mode, not a darkened Vice City). Settings → Appearance.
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
- **Close a running program** from its file: right-click a running `.exe`, or the folder it runs from → **Close the program**. It is matched by its file on the disk, never by its name, and Windows' own programs never get the option. Deleting a running program explains why Windows refuses (even to an administrator) and offers to close it first.
- **Works with Terminus** (the process manager, 1.8.0 or later): when it runs, Quai hands it the program to close, and Terminus closes it like its own *Close process*. Quai first checks that it is the real Terminus: Terminus must answer a fresh random question with an HMAC-SHA256 made with a random key it created on this PC (`%LocalAppData%\Terminus\bridge.key`, readable by your account only), over a named pipe open to your account only. A program merely named `Terminus.exe` is not trusted. Nothing goes over the network.
- **Versions and updates**: when a new release is out, a message tells you once (click it for the notes), and a filled colored "↑ version" pill stays next to Settings until you update; Quai looks again every hour while it is open; a window lists every release with its download size and notes, shows a progress bar, and can install any older version too. See [Updates](#updates).
- Clickable, editable breadcrumb, tabs restored at startup, sidebar (Favorites, Recent, OneDrive, Recycle Bin, Network, drives with free space). Everything opens inside Quai: the Recycle Bin, the Network, `shell:` places and shortcuts to folders never open a Windows Explorer window.
- Details / List / Icons views (thumbnails), sorting and columns, selection by keyboard, mouse and rectangle.
- Right-click menu that opens instantly, complete; **Show more options** (or Shift+right-click, Shift+F10) opens the full Windows menu (7-Zip, WinRAR, Git, sharing…), drawn in Quai's theme, like in the Windows 11 Explorer. **Open with** is a Quai submenu too: the applications for the file, with their icons, the default one first.
- The **Open**, **Save as** and **Select folder** windows of other programs (Chrome, Word…) are Quai's own while Quai runs: the choice is handed back to the program as usual, nothing is installed in it. **Use the Windows window** gives one back to Windows when needed.
- **Sort remembered per folder**, like the Explorer: sorting the Recycle Bin by date deleted does not change how other folders are sorted.
- **Programs that open the Explorer themselves** (`explorer.exe "folder"`, `explorer.exe /select,"file"`): while Quai is the default folder handler and is running, that Explorer window is closed at once and the folder opens in Quai, with the same file selected. The desktop, the taskbar, Home, This PC, the Control Panel and Explorer windows already open are never touched; `explorer.exe` itself is never changed. Also New ▸ (Windows file types), ZIP / extract, shortcut, Terminal.
- A file no application opens (`.env`, `.dll`…) shows the Windows **"Select an app"** picker instead of an error.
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

Quai is a single `.exe` file: there is no installer and nothing to set up. Windows 10 (version 1809 or later) or Windows 11, 64-bit.

### Step by step

1. **Download.** Open the [latest release](https://github.com/Skyarz31/quai/releases/latest) and, under **Assets**, download **`Quai.exe`**.
2. **Put it somewhere permanent.** Move `Quai.exe` to a folder you own and can write to, for example `C:\Tools\Quai` or a folder in your user profile. Avoid `C:\Program Files`: Quai updates itself by replacing its own file and never asks for administrator rights.
3. **(Optional) Verify the download.** Download `SHA256SUMS.txt` from the same release, then in PowerShell:

   ```powershell
   Get-FileHash .\Quai.exe -Algorithm SHA256
   ```

   The hash must match the line for `Quai.exe` in `SHA256SUMS.txt`.
4. **Run it.** Double-click `Quai.exe`.
   - If **Windows protected your PC** (SmartScreen) appears, click **More info**, then **Run anyway**. This is expected: the executable is not code-signed.
   - If Windows says the **.NET Desktop Runtime** is missing, click the download link it offers (or get the **.NET 8 Desktop Runtime, x64** from <https://dotnet.microsoft.com/download/dotnet/8.0>), install it, and run Quai again. Or use the standalone file below, which needs nothing.
5. **Pin it** (optional). While Quai is running, right-click its icon in the taskbar and choose **Pin to taskbar**. You can also create a shortcut on your desktop or in the Start menu.
6. **Choose your options** (optional). Open **Settings** (bottom of the sidebar) to pick the theme and language, to **start Quai with Windows**, or to **open folders with Quai**. Both Windows options are off by default and reversible, see below.

Quai checks for new versions at most every 12 hours (you can turn it off) and shows a small badge next to **Settings** when one is out. Nothing is installed without your click, see [Updates](#updates).

### Which file?

- **`Quai.exe`** (about 26 MB, recommended): needs the *.NET 8 Desktop Runtime*, already present on many PCs. Fastest startup.
- **`Quai-autonome.exe`** (about 228 MB): carries its own .NET, so nothing is needed on the PC, but it starts slower (about +600 ms). ("autonome" is French for "standalone".)

Each release also publishes `SHA256SUMS.txt` to verify your download.

### Uninstall

1. Run `Quai.exe --cleanup` (it removes the two optional Windows settings below, if you turned them on).
2. Delete `Quai.exe`.
3. Delete `%APPDATA%\Quai` if you also want to remove your settings.

Quai writes nothing else outside those places. In [portable mode](#features) (an empty `portable.txt` next to `Quai.exe`) everything lives in a `data` folder beside the exe, and deleting that folder is enough.

### Options that change the registry (all off by default, reversible, no administrator rights)

- **Start with Windows**: value `Quai` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- **Open folders with Quai**: verb `Quai` set as the default action of `HKCU\Software\Classes\Directory\shell` and `Drive\shell`, and the `open` and `explore` actions of those keys too (programs such as OneDrive's "Open folder" ask for them by name). The original values is backed up (`HKCU\Software\Quai\DefaultHandlerBackup`) and restored when turned off. Win+E, the desktop and the taskbar stay with Windows Explorer; Quai never touches `explorer.exe`.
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

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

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
