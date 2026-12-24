<div align="center">

<img src="src/Wander/Resources/wander.png" width="96" alt="">

# Wander

**A fast, free file explorer for Windows 10 and 11.**<br>
It takes the place of the Windows Explorer: Win+E, your folders, and the Open and Save windows of your programs.

### [Download Wander.exe](https://github.com/Skyarz31/wander/releases/latest/download/Wander.exe)

One file, nothing to set up. Open source. No account, no ads, no telemetry.

</div>

> [!IMPORTANT]
> **Wander is made by one person and is not signed with a paid certificate. The code is public, and each release comes with checksums.**
>
> This is why Windows may show a blue warning the first time you open it. [What to click](#step-by-step)

![Wander showing a folder of photos, with a large preview of the selected one](docs/images/wander.png)

## Why switch

- **Copies finish sooner.** 2,000 small files copy 13.7 times faster than with the Windows Explorer on an SSD, and a 1 GB file 2.1 times faster. [All the measurements](#measured-against-the-windows-explorer).
- **Search answers while you type.** 108,000 files that Windows had not indexed: 0.14 s, against 6.9 s. Filters such as `type:image`, `size:>10mb` or `content:invoice` are built in.
- **Mistakes can be undone.** `Ctrl+Z` brings back a copy, a move, a rename or a file sent to the Recycle Bin. A copy cut short by a crash can be resumed.
- **Two folders side by side**, tabs, a large preview with `Space`, bulk rename, folder synchronization, duplicate finder. No extra program to install.
- **It leaves Windows alone.** `explorer.exe` is never changed. Each part Wander takes over is asked first, and one command undoes them all.

| Two folders side by side (`F3`) | Every action in one place (`Ctrl+K`) |
|---|---|
| ![Two folders side by side in the dark theme](docs/images/dual-pane.png) | ![The command palette in the light theme](docs/images/palette.png) |

## Before you download

- **It needs .NET 10**, a free Microsoft component. If your PC does not have it, Wander installs it for you.
- **The desktop, the taskbar and the Control Panel stay with Windows.** Wander replaces the file explorer only, and shows its own right-click menu on the files of the desktop.
- **It speaks 12 languages**: English, French, German, Spanish, Italian, Portuguese, Polish, Russian, Turkish, Korean, Simplified and Traditional Chinese.

- **You can leave at any time.** [Uninstalling](#uninstall) gives Windows its explorer back and does not touch your files.

## Make Wander better with me

Wander is open to everyone, and **pull requests are welcome**, even for one word.

- **You speak another language?** Correct a translation or add yours. You can do it on the GitHub website, without installing anything.
- **You write C#?** Fix what annoys you, or build the feature you miss.
- **You do not write code?** [Open an issue](https://github.com/Skyarz31/wander/issues) to report a bug or suggest an idea.

[How to send a pull request](CONTRIBUTING.md) explains each step. And if Wander is useful to you, a star helps other people find it.

## Install

Wander is a single `.exe` file: there is no installer and nothing to set up. Windows 10 (version 1809 or later) or Windows 11, 64-bit.

### Step by step

1. **Download.** Open the [latest release](https://github.com/Skyarz31/wander/releases/latest) and, under **Assets**, download **`Wander.exe`**.
2. **Put it somewhere permanent.** Move `Wander.exe` to a folder you own and can write to, for example `C:\Tools\Wander` or a folder in your user profile. Avoid `C:\Program Files`: Wander updates itself by replacing its own file and never asks for administrator rights to do so.
3. **(Optional) Verify the download.** Download `SHA256SUMS.txt` from the same release, then in PowerShell:

   ```powershell
   Get-FileHash .\Wander.exe -Algorithm SHA256
   ```

   The hash must match the line for `Wander.exe` in `SHA256SUMS.txt`.
4. **Run it.** Double-click `Wander.exe`.
   - If **Windows protected your PC** (SmartScreen) appears, click **More info**, then **Run anyway**. This is expected: the executable is not code-signed.
   - If your PC does not have the **.NET 10 Desktop Runtime** (a free Microsoft component), Wander says so, downloads it from Microsoft and installs it: choose **Yes** when Windows asks. Wander then opens by itself. It does the same later if .NET 10 disappears from the PC.
5. **Pin it** (optional). While Wander is running, right-click its icon in the taskbar and choose **Pin to taskbar**. You can also create a shortcut on your desktop or in the Start menu.
6. **Choose what Wander takes over.** At the first start, a window explains each part (staying ready, folders and Win+E, administrator rights) before anything changes. If you keep administrator rights on, Windows then shows its own prompt: choose **Yes**. **Not now** leaves everything as it was, and you can change each part later in **Settings** (bottom of the sidebar).

Wander checks for new versions every 10 minutes and when you come back to its window (you can turn it off). When one is out, an **Update available** card stays at the bottom of the sidebar, with a button that does everything. Nothing is installed without your click, see [Updates](#updates).

### Which file?

**`Wander.exe`** (about 29 MB). It uses the *.NET 10 Desktop Runtime*, and installs it if the PC does not have it.

Each release also publishes `SHA256SUMS.txt` to verify your download, and `release-notes.json`, which Wander reads to show the notes in your language.

Up to version 1.4.8 there was also a `Wander-autonome.exe` (standalone). If you use it, download `Wander.exe` once in its place: the standalone copy finds no version after 1.4.8.

### Uninstall

**From version 1.4.4:** open **Settings**, **About**, then click the red **Uninstall…** button.

- Wander gives Windows its explorer back, then deletes itself. Your files are not touched.
- Tick **Also delete my settings, favorites and labels** to leave nothing behind.
- You can say why you are leaving. It is optional, and nothing is sent unless you choose to.
- If the administrator companion is installed, Windows asks for your authorization first.

**Up to version 1.4.3, or if Wander no longer opens:**

1. Run `Wander.exe --cleanup` (it removes the optional Windows settings below, if you turned them on; Windows asks for your authorization if the administrator companion is one of them).
2. Delete `Wander.exe`.
3. Delete `%APPDATA%\Wander` if you also want to remove your settings.

Wander writes nothing else outside those places. In [portable mode](#everything-it-does) (an empty `portable.txt` next to `Wander.exe`) everything lives in a `data` folder beside the exe, and deleting that folder is enough.

### Options that change Windows (all off until you accept them, reversible)

- **Start with Windows**: value `Wander` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- **Open folders with Wander**: verb `Wander` set as the default action of `HKCU\Software\Classes\Directory\shell` and `Drive\shell`, and the `open` and `explore` actions of those keys too (programs such as OneDrive's "Open folder" ask for them by name). The original values are backed up (`HKCU\Software\Wander\DefaultHandlerBackup`) and restored when turned off. It also points **Win+E** to Wander (`HKCU\Software\Classes\CLSID\{52205fd8-5dfb-447d-801a-d0b52f2e83e1}`). The desktop and the taskbar stay with Windows; Wander never touches `explorer.exe`.
- **Use administrator rights without asking again**: a copy of Wander in `C:\Program Files\Wander` and the scheduled task `Wander administrator companion`. Windows asks once to turn it on, once to turn it off.
- `Wander.exe --cleanup` removes them all in one command.

Data: `%APPDATA%\Wander\settings.json`, `labels.json`, `keys.json` (delete them to reset everything).

## Measured against the Windows Explorer

How many times faster Wander is:

| | SSD | Hard disk |
|---|---|---|
| Copy 2,000 tiny files | **x13.7** | **x11.7** |
| Copy 1,000 documents | **x13.1** | **x10.5** |
| Copy 150 photos | **x9.5** | **x3.4** |
| Copy 20 videos (812 MB) | **x3.5** | **x2.2** |
| Copy 1 file of 1 GB | **x2.1** | **x2.1** |
| Copy 1 file of 10 GB | **x5.3** | **x27** |
| Move 300 files on the same drive | **x21** | **x5.2** |
| Move 1 file of 10 GB from the SSD to the hard disk | **x16** | |
| Send 300 files to the Recycle Bin | **x8.8** | **x5.7** |
| Delete 2,000 tiny files | **x8.5** | **x2.4** |
| Delete 1 file of 1 GB | **x21** | **x22** |

| Search | Explorer | Wander |
|---|---|---|
| 108,000 items, not indexed by Windows | 6.9 s | 0.14 s (**x48**) |
| 88,000 items, indexed by Windows | 0.29 s | 0.19 s (**x1.6**) |

Measured on one PC, version 1.0.0 (1.2.2 for the 10 GB file), with files already in memory. The time is that of the operation; Windows may still be writing to the disk afterwards. For files that are not, the disk sets the speed. USB drives and the network were not measured. [All the times and how they were measured](docs/PERF.md). [Why big files are ready before the disk has finished, and why nothing is lost if the power goes off](docs/HOW-IT-WORKS.md#big-files-finished-before-the-disk-is).

## Everything it does

<details>
<summary><b>All the features</b></summary>

- **Four themes**: Vice City (blue and pink, light and flat), System (follows Windows), Light, Dark (a true neutral dark mode, not a darkened Vice City). Settings → Appearance.
- **Run (the Win+R equivalent)**: `Ctrl+Shift+R`, or type anything into the address bar or the palette: folder, program, `shell:startup`, `ms-settings:`, URL, `%APPDATA%` variables. History; `Ctrl+Shift+Enter` runs as administrator (Windows UAC prompt, never automatic).
- **Command palette** `Ctrl+K`: every action; search ignores accents.
- **Quick Look**: `Space` on a file shows it large (images, text, PDF first page, audio, video); arrows browse the folder.
- **Search in subfolders** `Ctrl+E`: in-memory name index, instant results, this folder or the whole drive, wildcards `*` and `?`, and filters: `type:image`, `ext:pdf`, `size:>10mb`, `date:week`, `content:word` (searches inside text files). Nothing is written to disk. The star keeps a search for next time.
- **Synchronize two folders** (Tools menu or palette): what is missing or older on each side is shown first, then copied. Nothing is deleted, and a replaced file goes to the Recycle Bin.
- **ZIP files** open like folders. Making and extracting them goes through the queue (progress, pause, cancel), and files dropped on a ZIP are added to it.
- **Disk usage analysis** (Tools menu or palette): folders by size, the largest files, exact duplicate files (size, then 64 KB, then SHA-256), with a safe "move to Recycle Bin".
- **Select by pattern** (`Num +` / `Num -`, `Num *` inverts), with the selection size in the status bar.
- **Dual pane** `F3` (`Tab` switches pane, `F5`/`F6` copy/move to the other pane), pane comparison, and a **preview pane** `Alt+P`.
- **Bulk rename** (`F2` on several items): find/replace, regular expressions, counter, pattern `{name}` `{n:3}` `{date}`, case, live preview, conflicts detected before anything is written.
- **Undo / redo** `Ctrl+Z` / `Ctrl+Y`: copy, move, rename, create, Recycle Bin (real restore).
- **Safer copies**: queue with progress, speed and time remaining, pause, cancel, conflicts. Different disks work at the same time, and waiting operations can be dragged to change their order. Optional byte by byte verification; operations interrupted by a crash can be resumed at the next start.
- **Color labels**, **folder sizes**, **grouping** (type, date, size), optional columns (date created, dimensions, attributes), icon zoom (`Ctrl` + wheel), interface size.
- **Back / Forward history**: right-click either button for the list of visited folders.
- **Workspaces** (saved sets of tabs and panes), **custom keyboard shortcuts** (`%APPDATA%\Wander\keys.json`), **portable mode** (create an empty `portable.txt` next to `Wander.exe`: settings then live in a `data` folder beside it).
- **Tools** in the context menu: checksum, symbolic links and junctions, copy path as…, open in Visual Studio Code.
- **Close a running program** from its file: right-click a running `.exe`, or the folder it runs from → **Close the program**. It is matched by its file on the disk, never by its name, and Windows' own programs never get the option. Deleting a running program explains why Windows refuses (even to an administrator) and offers to close it first.
- **Works with Terminus** (the process manager, 1.8.0 or later): when it runs, Wander hands it the program to close, and Terminus closes it like its own *Close process*. Wander first checks that it is the real Terminus: Terminus must answer a fresh random question with an HMAC-SHA256 made with a random key it created on this PC (`%LocalAppData%\Terminus\bridge.key`, readable by your account only), over a named pipe open to your account only. A program merely named `Terminus.exe` is not trusted. Nothing goes over the network.
- **Versions and updates**: when a new release is out, a message tells you once (click it for the notes), and a filled colored "↑ version" pill stays next to Settings until you update; Wander looks again every 10 minutes while it is open; a window lists every release with its download size and notes, shows a progress bar, and can install any older version too. See [Updates](#updates).
- Clickable, editable breadcrumb, tabs restored at startup, sidebar (Favorites, Recent, OneDrive, Recycle Bin, Network, drives). A click on **Drives** shows the free space of each one. Everything opens inside Wander: the Recycle Bin, the Network, `shell:` places and shortcuts to folders never open a Windows Explorer window.
- Details / List / Icons views (thumbnails), sorting and columns, selection by keyboard, mouse and rectangle.
- Right-click menu that opens instantly, complete; **Show more options** (or Shift+right-click, Shift+F10) opens the full Windows menu (7-Zip, WinRAR, Git, sharing…), drawn in Wander's theme, like in the Windows 11 Explorer. **Open with** is a Wander submenu too: the applications for the file, with their icons, the default one first.
- The **Open**, **Save as** and **Select folder** windows of other programs (Chrome, Word…) are Wander's own while Wander runs: the choice is handed back to the program as usual, nothing is installed in it. **Use the Windows window** gives one back to Windows when needed.
- **Sort remembered per folder**, like the Explorer: sorting the Recycle Bin by date deleted does not change how other folders are sorted.
- **Programs that open the Explorer themselves**, Win+E, This PC, the Recycle Bin and Network: they come up in Wander while it is the default and running, with the same file selected. A right-click on a file or a shortcut of the desktop opens Wander's menu too (**Settings > Windows** turns it off). The desktop itself, the taskbar and the Control Panel stay with Windows; `explorer.exe` itself is never changed. See [how it works](docs/HOW-IT-WORKS.md#what-it-replaces).
- **Always ready** (optional): Wander starts with Windows without a window and stays near the clock when you close it. Right-click its icon there, or in the taskbar, for your favorites.
- **Check-up** (Settings): finds what is wrong and repairs it, tells which program slows the right-click menu down, and exports your settings for another PC.
- **Files dragged from Outlook or a browser** can be dropped into a folder or on the sidebar.
- **Administrator rights asked only once** (optional): a small separate companion changes protected files and replaces the file windows of administrator programs. A yellow message appears each time, and Wander itself stays a normal program. See [what it does and its risk](docs/HOW-IT-WORKS.md#administrator-rights-optional).
- A file no application opens (`.env`, `.dll`…) shows the Windows **"Select an app"** picker instead of an error.
- Paths longer than 260 characters, Unicode names, Windows reserved names refused cleanly. Permanent deletion only with `Shift+Del` + confirmation.

</details>

<details>
<summary><b>Keyboard shortcuts</b></summary>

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

</details>

## Updates

Wander can tell you when a new version is out, and lets you install any published version, older ones included.

- **What it does**: at most once every 10 minutes it asks `api.github.com` for the public list of this repository's releases (one anonymous request, no identifier, nothing else is sent). Only stable releases count; drafts and pre-releases are ignored. You can turn it off in Settings → Updates and still check by hand in the Versions window.
- **Nothing is installed without your click.** The Versions window shows each release with its date, the size you would download, and its notes (in your language when a translation is published, in English otherwise).
- **Verification**: the download must come from a GitHub host over HTTPS, match the published size and SHA-256 (the release asset digest or `SHA256SUMS.txt`), be a Windows program, and report the version it is supposed to be. Otherwise nothing is replaced.
- **Rollback**: the running exe is renamed to `Wander.exe.old`, the new one takes its place, Wander restarts, and the `.old` file is deleted at the next start. Your settings are untouched.
- **No elevation**: if Wander sits in a folder you cannot write to, it says so instead of asking for administrator rights.
- **Scripting**: `Wander.exe --install-version 0.2.0 [--no-restart] [--out result.txt]` installs a published version without opening a window.

## Build

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows, and the **Desktop development with C++** tools of Visual Studio (or its Build Tools) for the small native start of `Wander.exe` (`src/Starter`). Without them the build works, but that `Wander.exe` does not install .NET 10 by itself.

```powershell
dotnet build src/Wander/Wander.csproj -c Release
dotnet test tests/Wander.Tests/Wander.Tests.csproj
dotnet publish src/Wander/Wander.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o pub-fd
```

Measurements: `Wander.exe --bench <folder>` (see [PERF](docs/PERF.md)).

### Translations

The source text is English and is its own key: `Tr("Open")`. Translations live in `src/Wander/Locales/<lang>.json` (12 languages); a unit test fails when a string is missing in any of them, and checks the placeholders. A missing text would show in English. To add a language, add `Locales/xx.json`, one line in `Loc.Languages`, and a `release-notes/<version>/xx.md` file per release.

### Releasing

Release notes live in `release-notes/<version>/en.md` (and one file per language). `tools/Build-Release.ps1` builds `Wander.exe` and produces `SHA256SUMS.txt` and `release-notes.json` (`{"en": "…", "fr": "…"}`), which the in-app Versions window reads. Publish these three files and nothing else: no copy of the exe under another name (`Quai.exe`), no standalone edition. The GitHub release body and `CHANGELOG.md` are in English.

## Learn more

[How it works, and how to undo it](docs/HOW-IT-WORKS.md) · [Measurements](docs/PERF.md) · [Compared with the Explorer, feature by feature](docs/PARITY.md) · [Architecture](docs/ARCHITECTURE.md) · [Design](docs/DESIGN.md) · [Original requirements](docs/BRIEF.md) · [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md)

Wander was called **Quai** up to version 0.3.36.

## License

MIT
