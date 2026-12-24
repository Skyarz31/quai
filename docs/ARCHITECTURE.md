# ARCHITECTURE

## Stack choice

Terminus is a **native .NET 8 / WPF** application (`net8.0-windows10.0.17763.0`, x64). It is not Electron or any heavy equivalent: **Wander keeps the same stack** (on .NET 10 since 1.4.4), which also lets `Skin.cs` and `Skin.xaml` be reused as they are (see `DESIGN.md`).

- **Why WPF and not Tauri?** The Terminus tokens are already written in XAML and C#, and the shell APIs (native context menu, icons, Recycle Bin, `IFileOperation`) are all Win32/COM, better served by .NET (P/Invoke, `ComImport`) than by a Rust → webview bridge.
- **No WebView**: no extra rendering process, so less RAM and no bridge latency.
- **Known performance risks**: WPF cold start and base RAM (about 50-70 MB) are close to the targets (< 300 ms, < 80 MB). Countermeasures: **ReadyToRun** publishing, no WinForms, window shown before any data loads. Each countermeasure is measured before adoption and recorded in `docs/PERF.md`. If WPF cannot meet the targets despite this, `PERF.md` says so in black and white rather than dressing up the numbers.

## Layout

```
src/Wander/
  Core/        pure logic, no UI or I/O (sorting, rename patterns, grouping, formatting, settings)
  Native/      P/Invoke and COM (shell, context menu, icons)
  Services/    folder reading, icon/thumbnail cache, operation queue, search index, updater, localization
  Views/       Skin.cs, windows, lists, menus, dialogs
  Resources/   Skin.xaml
  Locales/     <lang>.json (the English text is its own key)
tests/Wander.Tests/
release-notes/ <version>/en.md, fr.md — notes shipped with each release
docs/
installer/
```

## Principles

- Every disk access is asynchronous, batched and cancellable (`CancellationToken`); the UI thread only renders.
- Virtualized list (`VirtualizingPanel`, `Recycling` mode), like Terminus.
- File operations go through a single **queue** (progress, pause, cancel, conflicts) and write an undo journal (`Ctrl+Z`).
- Deletion: Recycle Bin by default; permanent deletion only after explicit confirmation.
- Native Windows context menu: through `IContextMenu` / `IShellFolder`, loaded lazily after the Wander menu is shown so a right-click is never delayed.
- No telemetry. The only network access is the optional, user-visible update check (see below).
- No change to the system or the registry outside a reversible, documented function.

## Dependencies (one line of justification each)

The application has **no third-party dependency** (only .NET 10 + WPF). Tests: `xunit` (MIT, test project only).

| Library | License | Status |
|---|---|---|
| `WPF-UI` 4.x | MIT | **Rejected.** Terminus uses it, but almost all its controls are overridden; dropping it reduces startup and RAM. The styles are rewritten in `Resources/Skin.xaml` with the exact Terminus values, Segoe Fluent icons. |
| `Microsoft.Data.Sqlite` | MIT | **Not needed.** Folder sizes are cached in memory and labels live in a small JSON file. |

## Decisions where the brief was ambiguous

The simplest and fastest choice was kept; it is noted here.

| Decision | Choice | Why |
|---|---|---|
| Project name | **Wander** | Short, in the spirit of "Terminus" (a station platform). |
| Stack | .NET 10 + WPF | See above. |
| Animations | Windows opens, closes, minimizes and restores with the standard Windows animation; menus, tooltips and drop-downs fade in; loading indicators move. All follow the Windows "animation effects" switch | Wander's windows keep the standard caption / frame styles (`WindowStyle=SingleBorderWindow`; `WindowChrome` hides the caption), which is what makes Windows animate them. With `WindowStyle=None` Windows plays nothing. |
| Repository visibility | Private by default | Can be changed at any time. Note: the update check reads the public release list, so it needs a public repository. |
| Start with Windows | Option **off by default**, key `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (value `Wander`, runs `Wander.exe --startup`) | Explicitly requested; reversible from Settings, no administrator rights, never touches `explorer.exe`. |
| Native context menu | `IContextMenu/2/3` on a dedicated STA thread, added asynchronously after the Wander menu | No latency on opening; 7-Zip, Git, etc. entries kept. The COM interfaces are declared flat (no inheritance) to guarantee the vtable order. Verbs Wander already provides (copy, cut, delete, rename, properties…) are hidden on the native side. |
| Publishing | Single-file executable (`PublishSingleFile`, ReadyToRun, uncompressed), framework-dependent, the only program of a release | Starts about 600 ms faster than a self-contained one, and installs .NET by itself when it is missing. A self-contained edition was also published up to 1.4.8. Compression divides the size by 2.5 but doubles the RAM. |
| Deletion | Recycle Bin by default, written directly in the format of Windows (`Services/FastRecycle.cs`: a `$I` record and a rename), or through `IFileOperation` for anything unusual (cloud folders, links, other drives, a full bin, policies), where `Services/ShellRecycle.cs` refuses any item Windows would delete for good, permanent only through `Shift+Del` with confirmation, or if the Recycle Bin fails (confirmation asked again) | Never a silent loss of data. |

## v0.2

- **No third-party dependency** added: ZIP through `System.IO.Compression`, shortcuts through COM `WScript.Shell`, the Recycle Bin read straight from `$Recycle.Bin` (`Core/RecycleBinStore.cs`), named pipes through `System.IO.Pipes`.
- **Search** (`Services/SearchIndex.cs`): in-memory name index (arrays of structs in blocks of 65,536, lower-case names), built in parallel per top-level folder with `FileSystemEnumerable` (symbolic links not followed), searchable while it is being built, released 2 minutes after the search is closed. **Choice: no MFT / USN journal reading**, because it needs raw volume access and therefore elevation; the rule is never to elevate without saying so. If ever wanted: a second elevated process, started on explicit request, sending the index over a named pipe.
- **Undo / redo** (`Services/UndoStack.cs`): stack of inverse actions (rename, move, create, Recycle Bin). Restoring from the Recycle Bin moves the `$R` data back to the original path recorded in its `$I` record (never overwriting: a clash gets a "(restored)" suffix).
- **Default folder handler** (`Services/DefaultHandler.cs`): HKCU only, backup/restore of the original value, tested on a test subkey (never the real keys in tests). `Wander.exe --cleanup` removes everything.
- **Single instance** (`Services/SingleInstance.cs`): named mutex + a named pipe restricted to the current user. The message is a path; it is checked (`Directory.Exists`) and never executed. Disabled in test modes (`--secondary`, `--bench`, `--shellmenu`) and with `--new-instance`.
- **Dual pane**: two independent `FolderView`s; the active pane carries the state (`_view`, `_crumb`) used by every command.
- **Labels** (`Services/LabelStore.cs`): `%APPDATA%\Wander\labels.json` (path → color); nothing is written into the files or their NTFS streams.

## v0.3

- **Localization** (`Services/Loc.cs`): the English source text is its own key, `Tr("Open")`, so there are no resource files to keep in step with the code. `Locales/<lang>.json` maps English → translation and is embedded; a missing entry falls back to English. A unit test checks that every `Tr("…")` literal has an entry in every language, with the same placeholders.
- **Updates** (`Services/Updater.cs`, `Views/VersionsWindow.cs`): inspired by the update flow of the VODKA launcher (stable releases only, SHA-256 and size verification, host allow-list, rename-based install with a `.old` backup, rollback to older releases). Details and privacy in the README. The notes shown in the app come from the build itself after an update (`Wander.Notes.*.md` embedded resources, from `release-notes/<version>/`) and from the `release-notes.json` asset for other versions; Markdown is rendered by a tiny dedicated view (`Views/NotesView.cs`).
- **Queue durability** (`Services/QueueJournal.cs`): one small journal file per process under `%APPDATA%\Wander\queue\`; at the next start, journals of processes that no longer exist are offered for resumption (already copied files are skipped).
- **Moving a big file to another drive** (`Services/KeptOriginals.cs`): the original is renamed and hidden, noted in `%APPDATA%\Wander\moving` beforehand (written through to the disk), and deleted after `FlushFileBuffers` on the copy. The copy is found by its file number, so it can be renamed meanwhile. At the next start: same Windows session, the copy is still whole in memory and is flushed; otherwise both files are compared byte by byte.
- **Copy verification**: after a copy, every byte of source and destination is compared before the original is deleted (moves) or the temporary file replaces the target (overwrites).
- **Disk usage** (`Services/DiskUsage.cs`): parallel scan per top-level folder, reparse points skipped; duplicates by size, then a 64 KB hash, then full SHA-256.
- **Search filters** (`Services/SearchQuery.cs`): `type:`, `ext:`, `size:`, `date:`, `content:` parsed into a small query object applied to the in-memory index; content search reads text files up to 5 MB in parallel.
- **Quick Look** (`Views/QuickLook.cs`): images, text, PDF first page (`Windows.Data.Pdf`, part of the Windows SDK projection, no package), audio and video through `MediaElement`.
