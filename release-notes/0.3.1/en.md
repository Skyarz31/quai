### New
- **Independent from the Windows Explorer**: the Recycle Bin and the Network now open inside Quai. The Recycle Bin shows each item's original location and deletion date, with *Restore*, *Restore all*, *Delete permanently* and *Empty Recycle Bin* (buttons above the list, right-click, palette). Drop files on the sidebar's Recycle Bin to delete them. `\\computer` lists a computer's shared folders.
- **Windows places stay in Quai**: `shell:startup`, `shell:appdata`, `shell:RecycleBinFolder` and the rest of the `shell:` places, from the address bar or Run, open as folders in Quai, and so do shortcuts (`.lnk`) that point to a folder.
- **No animations**: windows open, close, minimize and restore instantly, and menus, tooltips and drop-downs appear without any fade or slide. Only the loading indicators move.

### Changed
- Restoring from the Recycle Bin (including `Ctrl+Z` after a delete) no longer goes through the Windows shell: it is faster, never overwrites an existing file (the restored copy gets a "(restored)" suffix), and recreates a missing folder.
