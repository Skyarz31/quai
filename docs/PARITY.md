# Parity with Windows File Explorer

State as of v0.3.1. ✅ done · ⚠️ partial (see note) · ❌ not done · ➕ on top of Explorer.

## Navigation

| Explorer feature | Wander | Note |
|---|---|---|
| Editable address bar, clickable breadcrumb with subfolders | ✅ | `Ctrl+L`, `Alt+D`, `F4`, autocompletion |
| Typing a command in the address bar (`notepad`, `shell:startup`, URL) | ✅ | Same behavior as Explorer |
| Back / forward / parent, mouse buttons 4 and 5 | ✅ | `Alt+←/→/↑`, `Backspace` |
| History drop-down | ✅ | Right-click on Back / Forward: the list of visited folders |
| Tabs (Windows 11) | ✅ | Drag to reorder, middle click to close, restored at startup |
| New window | ✅ | `Ctrl+N` (a 2nd launch of Wander opens a tab in the existing window) |
| Quick access / favorites by drag and drop | ✅ | "Favorites" section |
| Recent files | ✅ | "Recent" (the Windows Recent folder) |
| This PC with free space of drives | ✅ | Tiles with a gauge and "X free of Y", kept up to date while shown; red under 10 % free. Click "Drives" or "This PC" |
| User folders, OneDrive | ✅ | OneDrive if present |
| Tree with expandable folders | ✅ | |
| Recycle Bin | ✅ | Shown inside Wander (original location, deletion date): restore, restore all, delete for good, empty. Drop files on it to delete them |
| Network, UNC paths `\\server\share` | ✅ | "Network" lists mapped drives and the computers Windows finds; `\\computer` lists its shared folders. Computers Windows cannot discover are typed in the address bar |
| Libraries, Linux/WSL in the pane | ❌ | `\\wsl$\` can be typed in the address bar |

## Display

| Feature | Wander | Note |
|---|---|---|
| Details, List, Icons | ✅ | `Ctrl+1/2/3` |
| Image and video thumbnails | ✅ | Windows thumbnail cache |
| Sortable, resizable, hideable columns | ✅ | Name, Date modified, Type, Size, plus optional Date created, Dimensions, Attributes (right-click the header) |
| Hidden files, extensions | ✅ | `Ctrl+H` |
| Navigation pane (show/hide) | ✅ | `Ctrl+B` |
| Preview and details pane | ✅ | `Alt+P`: images, text, folders, properties |
| Several icon sizes | ✅ | `Ctrl` + wheel in the Icons view (tiles and content layouts: ❌) |
| Group by | ✅ | Type, date, size (right-click the header) |
| Selection check boxes | ❌ | |
| Open items with a single click | ✅ | Settings → Files |
| Extra large / large / medium / small icons | ✅ | View menu (right-click the background) |
| Compact density | ✅ | Settings |
| Type the first letters of a name to jump to it | ✅ | |

## File operations

| Feature | Wander | Note |
|---|---|---|
| Copy, cut, paste, drag and drop (`Ctrl` copies, `Shift` moves) | ✅ | Queue with progress, speed, time left, pause, cancel; resumes after a crash |
| Conflicts: replace / skip / keep both / apply to all | ✅ | |
| Rename (`F2`, slow click) | ✅ | |
| Bulk rename | ➕ | `F2` on several items: find/replace, regular expressions, counter, pattern, case, preview |
| Delete to the Recycle Bin, permanently (`Shift+Del`) | ✅ | Confirmation for permanent deletion |
| Undo / redo (`Ctrl+Z` / `Ctrl+Y`) | ✅ | Copy, move, rename, create, Recycle Bin (real restore) |
| New folder / file / shortcut / Windows types (Word, BMP…) | ✅ | `ShellNew` entries read from the registry |
| Properties, "Open with", "Send to", sharing, 7-Zip, Git… | ✅ | Native Windows menu added below the Wander menu |
| Run as administrator | ✅ | Through the native menu; Windows UAC prompt |
| Compress to ZIP, extract | ✅ | ZIP only in Wander (7z, rar: through the native menu if installed) |
| Copy path | ✅ | `Ctrl+Shift+C`, and "Copy as…" (quoted, forward slashes, file:// link) |
| Open in Terminal | ✅ | Windows Terminal, otherwise PowerShell |
| Image rotation, burn, print, format, eject | ⚠️ | Only through the native menu (Windows verbs) |
| Map / disconnect network drive, uninstall a program, disk cleanup, optimize drives, Windows settings | ✅ | Command palette (`Ctrl+K`), "Windows" group |
| OneDrive sync status (badges) | ✅ | Read-only, in the background; status bar summary |
| Verify copies with a checksum | ➕ | Optional, Settings |
| Checksum, links and junctions, open in VS Code | ➕ | Context menu → Tools |

## Search and launch

| Feature | Wander | Note |
|---|---|---|
| Search in subfolders | ✅ | `Ctrl+E`: instant file names, this folder or the whole drive, wildcards `*` `?` |
| Search inside file contents, date/size/type filters | ✅ | `content:`, `date:`, `size:`, `type:`, `ext:` |
| Filter the current folder | ➕ | `Ctrl+F` |
| Instant NTFS index through the USN journal | ⚠️ | Replaced by an in-memory index that needs no administrator rights (see ARCHITECTURE.md) |
| **Run (Win+R)** | ✅ | `Ctrl+Shift+R`, or type in the palette `Ctrl+K`, or in the address bar |

## On top

Dual pane (`F3`) and pane comparison, command palette (`Ctrl+K`), Quick Look (`Space`), disk usage analysis with duplicates, select by pattern, color labels, folder sizes, workspaces, custom shortcuts, portable mode, 4 themes (Vice City, System, Light, Dark), reversible default folder handler, single instance, 12 languages, versions and updates with rollback.

## What Wander will not do
Replace `explorer.exe` as the Windows shell (desktop, taskbar, `Win+E`): explicitly excluded by the requirements.
