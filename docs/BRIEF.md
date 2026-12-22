# Requirements — Wander

A file explorer for Windows 10/11 that replaces Windows Explorer: faster, nicer, more useful, without the superfluous. A personal project: no telemetry, no account, no ads, 100% free.

Work in phases. At the end of each phase: the app builds, starts, is tested, a summary of at most 5 lines, then the next phase.

## 0. Before writing code

1. Read the Terminus project (`~/Desktop/Projets/Terminus`) and extract: tech stack, design tokens (palette, typefaces, radii, shadows, spacing, density), recurring components (title bar, list, context menu, buttons, search, scroll bars, tooltips, animations), visual tone. The result goes into `docs/DESIGN.md`: the only source of visual truth, exact Terminus values, no new identity. Components absent from Terminus (tree, tabs, preview, breadcrumb) are derived in the same language.
2. Stack choice: keep Terminus's if it is native/light. If Electron or an equally heavy equivalent: Tauri 2 (Rust + web UI with the same CSS tokens) or an equivalent native stack. Three lines of justification in `docs/ARCHITECTURE.md`.
3. A short name in the spirit of "Terminus": **Wander**.

## 1. Complaints about Windows Explorer (by priority)

1. Slowness and lag (opening a folder, closing, right-click, renaming, memory leaks, crashes).
2. Missing features: dual pane, folder sizes, bulk rename, preview, color labels, fast tabs, advanced shortcuts.
3. Broken or slow search (reference: Everything).
4. Clutter: recommendations, Copilot, buttons everywhere, too many clicks to rename / create a folder.
5. Alternatives and their flaws: Files (slow, heavy), OneCommander (many controls, confusing navigation), Directory Opus / Total Commander (paid or ugly, learning curve), free tools (dated or complex).

Positioning: as fast as Directory Opus, as beautiful and simple as Files/OneCommander, free, no learning curve.

## 2. Non-negotiable principles

- **Performance first** (measurements in `docs/PERF.md`): cold start < 300 ms, a 10,000-file folder < 100 ms for the initial display, 60 fps scrolling, idle RAM < 80 MB. Asynchronous batched enumeration, virtualized list, deferred icons/thumbnails with disk cache, nothing on the UI thread, cancellation when changing folder. No preloading at Windows startup.
- **Simplicity**: nothing useless on screen. Common actions (rename = F2 or 1 click, new folder, copy, paste, delete) in a single action.
- **Keyboard everywhere** and a command palette (`Ctrl+K`).
- **Safe**: Recycle Bin by default, permanent deletion with explicit confirmation, operation queue with progress, pause/cancel, conflict handling (replace / skip / rename / apply to all). Never a silent loss of data.
- **Faithful to Terminus**: dark theme first, light as an option, animations ≤ 150 ms, respect Windows' "reduce animations".

## 3. Phases

### Phase 1 — Foundation (usable MVP)
- Custom Terminus-style title bar, clickable and editable breadcrumb (`Ctrl+L` / `Alt+D`, autocompletion).
- Side tree: Quick access / Favorites, drives, user folders. Favorites by drag and drop.
- Details, List, Icons/thumbnails views. Configurable sorting and columns. Mouse + keyboard + rectangle selection.
- Tabs (open, close, reorder, restore), Back / Forward / Parent.
- Copy, cut, paste, drag and drop, rename, delete, new folder/file, properties. Operation queue with progress.
- Open with the default application, "Open with".
- Terminus-style right-click menu including the native Windows context menu entries (through the shell API), without slowness.
- Hidden files, visible extensions, quick toggle.

### Phase 2 — What Windows refuses to do
- Dual pane (`F6` / `Ctrl+Shift+D`), tabs per pane, copy/move to the other pane in one gesture.
- Folder sizes in the background, non-blocking, cached, "calculate" button on demand.
- Bulk rename: numbering, date, replace, regex, before/after preview, undo.
- Preview pane: images, PDF, colored text/code, audio/video, archives. Quick preview on the space bar.
- Color labels and favorites per file/folder, filterable.
- Undo / Redo (`Ctrl+Z` / `Ctrl+Y`) for move, rename, Recycle Bin.

### Phase 3 — Instant search
- Near-instant name search on an NTFS drive (USN journal / MFT, in the spirit of Everything), with a fallback that needs no special rights. Filters for type, size, date, folder. Search as you type, relevance sorting.
- Optional content search in the current folder.

### Phase 4 — Really replace Explorer
- Default handler for opening folders/drives, `Win+E` if possible, **reversible**: a "Restore Windows Explorer" button + an uninstall script.
- Never touch `explorer.exe` as the shell (taskbar, desktop, Start).
- "Show in folder" from other applications, network/SMB, removable drives + eject, OneDrive without slowing the list.
- A single reused window, session restore.

### Phase 5 — Polish
- Simple settings, themes, density (compact / comfortable), customizable shortcuts.
- Accessibility: contrast, full keyboard, screen reader, DPI.
- Light installer + portable version, manual update.
- Tests: conflicts, paths > 260 characters, Unicode, Windows reserved names, 100,000-file sets to validate `docs/PERF.md`.

## 4. Deliverables and method

- A clean repository: `README.md`, `docs/DESIGN.md`, `docs/ARCHITECTURE.md`, `docs/PERF.md`.
- Small, clear commits, one per feature.
- No needless dependency, each justified in one line in `docs/ARCHITECTURE.md`.
- Measure before optimizing, record the numbers.
- Ambiguous decision: the simplest and fastest option, noted in `docs/ARCHITECTURE.md`.
- No system/registry change outside a reversible, documented function. Never elevate rights without warning.
