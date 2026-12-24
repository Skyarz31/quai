# Changelog

Notes for each release are also published with it (the GitHub release body and a `release-notes.json` asset that the app reads, with translations).

## 1.4.11

### Fixed
- **"Save as" keeps the name you type.** When Windows hides the extensions of files, the file was saved under its first name, and in the first folder, whatever you had chosen.
- **The name you type no longer goes away** when a file comes or goes in the folder while another one is selected.

## 1.4.10

### Fixed
- **`Wander.exe` has its icon in the download list of Chrome.** Chrome showed the plain icon of a program without one.

## 1.4.9

### Changed
- **One program to download: `Wander.exe`.** Releases no longer have `Quai.exe`, `Quai-autonome.exe` and `Wander-autonome.exe`. `Wander.exe` installs .NET by itself when the PC does not have it.
- **If you use `Wander-autonome.exe`**, download `Wander.exe` once in its place: the standalone copy finds no version after 1.4.8. Your settings stay.

## 1.4.8

### New
- **Wander's own window to choose an app.** **Open with > Choose another app…** shows the apps of the PC in Wander, and you can look for another one. Tick **Always use this app** to open that type of file with it in Wander; Windows keeps its own default app.

### Fixed
- **The menu no longer stays on the screen** while you choose an app.
- **No file window of Windows any more in Wander.** Exporting or importing the settings, for example, now uses Wander's window.
- **A new version shows up by itself.** The **Update available** card could wait until you clicked the version number. Wander now looks every ten minutes, and when you come back to its window.

## 1.4.7

### New
- **Wander tells which program keeps you from renaming.** When a file or folder is in use, a small window names the program, and one button closes it and finishes the renaming. Wander never offers to close a program of Windows, and says so when Wander itself is the one.

### Fixed
- **Clearer reasons when Windows refuses.** Renaming, moving or deleting could show a raw message such as "Access to the path is denied" instead of Wander's explanation.

## 1.4.6

### Improved
- **You can no longer miss an update.** An **Update available** card stays at the bottom of the sidebar, and one click on its button downloads the new version, installs it and restarts Wander. Wander also looks for new versions every hour instead of every 12 hours.
- **The administrator companion has its own yellow card** when it must be updated, or when Wander was moved or renamed and the companion no longer answers it. One click, then accept the Windows prompt.

### Fixed
- **Letting go of a mouse selection does nothing else.** When the button was released over a column title, the list was sorted; over the address bar, another folder opened.

## 1.4.5

### New
- **Wander's menu on the desktop.** Right-click a file, a folder or a shortcut of the desktop: Wander's menu opens instead of the one of Windows, while Wander runs and opens your folders. **Shift + right-click** still opens the Windows menu, and a switch in **Settings > Windows** turns this off.

## 1.4.4

### New
- **Uninstall Wander from its settings.** A red button in **About** gives Windows its explorer back and deletes Wander, with your settings too if you ask for it. You can say why you are leaving: tick a reason or write your own, and send it on GitHub.

### Improved
- **Wander now uses .NET 10**, because Microsoft ended support for .NET 8 in November 2026. If your PC does not have this free Microsoft component, Wander downloads it from Microsoft and installs it when it opens: accept the Windows prompt. This happens once.

## 1.4.3

### New
- **Wander installs .NET 8 by itself.** On a PC that does not have this free Microsoft component, `Wander.exe` says so, downloads it from Microsoft, installs it (accept the Windows prompt) and opens. If .NET 8 disappears later, it does the same again.

## 1.4.2

### Fixed
- **The arrow of a folder in the sidebar turns** when you unfold or fold it.

## 1.4.1

### Improved
- **The question asked when a file already exists is now small**, like the one of Windows: Skip, Keep both, Replace. "Compare" shows both files, their dates and sizes. The same goes for folders.

### Fixed
- **Files that are only online (OneDrive) are no longer downloaded by themselves.** The preview, a search in contents, the duplicates and the question before a replacement did it. Press Space to open one.
- **Attachments dragged from a web mail** (Gmail, Outlook on the web) can be dropped into a folder or on the sidebar.

## 1.4.0

### New
- **Synchronize two folders** (Tools menu or Ctrl+K): Wander shows what is missing or older on each side, and copies it once you agree. Nothing is deleted.
- **Open and Save windows appear about twice as fast**, and have a right-click menu: open, copy, paste, rename, delete, new folder.
- **ZIP files are made and extracted in the queue**: progress, pause and cancel. Drop files on a ZIP to add them.
- **Operations on different disks run at the same time**, and you can drag those that wait to change their order.
- **Files dragged from Outlook or a browser** can be dropped into a folder or on the sidebar.
- **Saved searches**: click the star in the search window.
- **Your favorites near the clock and in the taskbar**: right-click the Wander icon.
- **Take your settings to another PC**: Settings › Check-up › Export.
- **The check-up finds the program that slows your right-click menu down.**
- **Duplicates**: "Keep one of each" sends the other copies to the Recycle Bin, after showing them.
- A list of the checksums of verified copies can be saved.
- **The twelve languages are now translated in full.**

### Fixes
- **A replaced file of a OneDrive folder goes to the Recycle Bin too**, and Ctrl+Z brings it back.
- A folder whose drive was unplugged says so. A slow folder is shown at once with what Wander already knew.
- The hidden data attached to folders is copied with them.
- Every text can be read in every theme and with every accent color.
- **The administrator companion starts more safely.** If you use it, accept the Windows prompt after this update: it brings the companion up to date.

## 1.3.0

### New
- **When a name is already taken, Wander shows both files**, says which one is newer and whether they are identical, and can replace only the older ones. Before merging two folders it tells you what will change.
- **A replaced file goes to the Recycle Bin**, and Ctrl+Z brings it back. (Not on network folders or when the disk is nearly full: the window says so.)
- **ZIP files open like folders**: right-click, "Browse inside". Open, preview, copy or extract what you need.
- **Preview of PDF pages, videos and sounds**, in the preview pane (Alt+P) and with the space bar.
- **Search filters by kind, date and size**, and accents no longer matter. From This PC, all drives are searched.
- **Open and Save windows**: new folder, big icons, filter, recent folders, and the options of the program.
- **Accent color**: ten choices in Settings › Appearance.
- **Keyboard shortcuts on one page**: F1 or ?. Ctrl+Shift+T reopens a closed tab, and Tab reaches the buttons of the toolbar.
- **Check-up** in Settings: finds what is wrong, in plain words, with repair buttons. Settings and labels are saved every day and can be restored.
- After a crash, Wander starts again with your tabs.
- Start a waiting operation at once, and see what a copy replaced, renamed or skipped.
- Folders, messages and panels arrive with a short animation.

### Fixes
- **A file can no longer be dragged away while you type its name.**
- **Deleting or renaming a file whose name ends with a dot or a space could act on another file.**
- Links to folders were copied as empty folders.
- **The file type chosen in "Save as" now reaches the program**, and a program no longer waits forever if Wander stops.
- A rename was cut short when many files arrived in the folder.
- The settings of a new installation were not saved.
- Names with accents were sorted after Z. Folders you may not open were shown as empty.
- Two operations that want the same names now ask instead of failing. Wander warns when the disk is too small for a copy.
- A download of an update that goes silent now stops with a message.
- Columns, address and toolbar are no longer cut in a narrow window. Large icons are sharp. Check boxes are readable in the dark theme.
- Less memory used by the Open and Save windows, and grouping a very large folder no longer freezes the window.

## 1.2.10

### Fixes
- **"Save as" and "Open" no longer flash.** The Windows window showed for an instant before Wander's took its place. It now stays invisible from the start.

## 1.2.9

### Fixes
- **"Save as" opens once.** Several Wanders could run at the same time without a window, and each one showed its own. Now a single one answers, and this version closes by itself the old ones left behind by past updates.
- A window opened with "New window" really closes. If a copy is under way, Wander finishes it first.
- **The missing file icons are back** (.pdf, .zip, .png, .txt…): they stayed blank pages.
- **Renaming to a name that is already taken now asks**: Replace, Keep both or Cancel. The replaced file goes to the Recycle Bin, and Ctrl+Z puts everything back.

### Easier to read
- **Downloads shows the latest arrivals first**, unless you choose another order.
- In the sidebar, the arrow only shows next to folders that contain other folders.

## 1.2.8

### Folder sizes
- **Every folder gets its size**, however many there are. Before, only the first 400 of a list did, so the others could not be sorted by size.

## 1.2.7

### Fixes
- **The Recycle Bin of the desktop opens straight in Wander**, without a Windows Explorer window flashing first. It keeps its full/empty icon, and you can still drop files on it. This applies when "Open folders with Wander" is on, and is undone when you turn it off.
- **Sorting by size works for folders** too. The list puts itself in order as the sizes are computed.

## 1.2.6

### Drives
- **A USB stick or disk you plug in appears in the sidebar by itself**, and disappears when you remove it. Its favorites do the same. Before, Wander had to be restarted.
- Each drive has its own icon in the sidebar.

## 1.2.5

### Free space of the drives
- **A click on "Drives"** in the sidebar now shows every drive with its icon, a gauge and the free space ("176 GB free of 931 GB"). "This PC" shows the same.
- The gauge turns red when less than 10 % is left.
- The numbers follow by themselves while you copy or delete, and a drive you plug in appears there.

## 1.2.4

### Administrator companion
- **It asks before it changes files**: one click in its own yellow window, good for ten minutes. A normal program cannot click there for you.
- It no longer copies files that only an administrator may read, and nobody can swap a folder while it works.
- **It did not follow the updates**: Wander now tells you when it is old. One click and the Windows prompt update it.

### Archives, copies and undo
- **ZIP**: each extracted file is checked. Damaged files are listed instead of being given as good. Files from a downloaded archive keep the Internet warning.
- **Interrupted copies**: a big file gets its name only once complete.
- **Undo**: one item that cannot come back no longer blocks the others, nor the older actions. Redo brings back your file with its content, never an empty one.

### Every day
- **Keyboard**: the arrows go on from where you were after a refresh, a deletion or Back. Shift + arrow selects a whole range in every view.
- **Tabs** keep their selection, scroll position and filter. A tab on an unplugged drive is no longer lost.
- **Address bar**: `cmd`, `notepad a.txt`, a web address or a subfolder name now work.
- **Two windows** no longer erase each other's favorites and settings.
- The terminal opens in folders with a `;` in their name. Screen readers now read the buttons, tabs and sidebar.

## 1.2.3

A full audit of Wander found cases where a file could be lost. They are fixed here: please update.

### Files that could be lost
- **"Keep both" when moving to another drive** could give the same name to two files, and one was destroyed.
- **Deleting where there is no Recycle Bin** (network, USB stick) deleted for good without a word. Wander now asks first.
- **"Retry"** replaced files you had chosen to skip. It now does only what failed. Resuming after a crash asks before replacing a different file.
- **Moving a file onto itself** through another path (a share of the same PC), then "Replace", deleted it.

### Operations that said "done" too soon
- A folder that cannot be read is now reported instead of being left out of the copy.
- A ZIP now lists the files it could not include. Documents open in another program are included when that program allows it.
- A bulk rename that is interrupted no longer leaves random names.

### No more freezes
- **Computer or NAS turned off**: Wander starts in 2 s instead of 43 s with such a favorite, and no longer freezes when you open one.
- **Sorting or refreshing with many files selected**: 0.04 s instead of 5 s with 4,000 files.

### Settings
- A damaged settings file no longer erases your favorites: the previous version comes back.

## 1.2.2

### Faster
- **Moving a big file to another drive**: 3 s instead of 55 s for 10 GB, from an SSD to a hard disk (the Windows explorer: 52 s).

### How it stays safe
- The original is only hidden at first. Wander deletes it once the copy is really on the disk, about a minute later: the space is freed at that moment.
- If the power goes off in between, Wander finishes the move at its next start, or puts the original back if the copy is damaged. [The details](https://github.com/Skyarz31/wander/blob/main/docs/HOW-IT-WORKS.md#big-files-finished-before-the-disk-is).
- For files over 256 MB between two internal drives. The rest works as before.

## 1.2.1

### Fixed
- **Updating could fail** with "Cannot create a file when that file already exists", when a Wander started before the previous update was still open. If you see it: restart the PC, then update.
- **Copying a very big file was slow**: past about 4 GB, Wander took twice as long as the Windows explorer.

### Much faster with very big files
Copy of one 10 GB file, against the Windows explorer:
- on an SSD: 1.5 s instead of 8 s when the file is in memory, 3 s instead of 7 to 11 s when it is not;
- from an SSD to a hard disk: 3 s instead of 52 s;
- from a hard disk, file in memory: 2 s instead of 8 to 51 s;
- from one place to another of the same hard disk: 69 s instead of 127 s.

The copy is complete and can be used at once; Windows finishes writing it to the disk in the background (about 10 s on an SSD, 50 s on a hard disk). Do not cut the power meanwhile.

### Not faster
- A file that must first be read from a hard disk, and a move from one drive to another: the disk sets the speed. Before a move deletes the original of a big file, Wander now waits until the copy is really on the disk.

## 1.2.0

### Faster
- **Search**: 3 to 13 times faster for most words once the list is ready (264,784 items: "notepad" 4.4 → 0.35 ms, "dll" 21 → 7 ms).
- **Folder sizes**: about 6 times faster on an SSD (`C:\Windows`: 4.2 → 0.7 s). Disk usage: 2 to 5 times.
- **Duplicates**: about 9 times faster on an SSD. **Verified copies**: the check of a 1 GB file is 16 times faster on an SSD, 4.5 times on a hard disk.
- **Sorting 100,000 files**: 3 to 5 times faster, and 10 to 12 times when the list is grouped.
- **Showing the rows of a folder** takes about a third less time, **pictures** appear 1.4 times faster, and Wander starts about 30 ms sooner.

### More accurate
- **Search puts the best match first**: the exact name, then names that start with your word, then a word inside the name, then the rest.
- Search looks at every match before choosing the best ones, and files deleted or renamed since the list was read leave the results.
- **Disk usage**: the list of largest files could miss some big files. Fixed.
- Verified copies are now compared byte by byte.

### Not faster
- Plain copies and deletions: every other method tried was no better. They were already 2 to 53 times faster than the Windows explorer on an SSD.

## 1.1.0

### Changed
- **New Settings window.** Four pages chosen on the left (Appearance, Files, Windows, About), settings grouped in cards, and a short explanation under each one instead of a hidden tip.
- **Themes are chosen from pictures**, as in SZ Uninstaller: a small window drawn with the real colors of System, Light, Dark and Vice City. The theme changes at once.
- **Light and Dark are easier to read**: they now use the colors of SZ Uninstaller, with more contrast for gray text, links, warnings and filled buttons.
- Switches slide, pages fade in, and the Settings window follows the interface size.

## 1.0.2

### Fixed
- **Only one Wander runs at a time.** Each folder opened from another program started one more complete Wander, instead of a tab in the window already open: slower, more memory, and several icons near the clock. This was wrong since the first versions.
- After this update, restart the PC once, or quit the extra Wander icons near the clock.

## 1.0.1

### Fixed
- **Win+E no longer flashes an empty Explorer window** before Wander. Windows 11 keeps a hidden Explorer window ready and showed it whatever the settings said. Wander now takes Win+E itself, so the Explorer does not open at all.
- When a program opens the Explorer itself, that window is made transparent as soon as it is created, then replaced by Wander. The pages Wander does not replace, such as the Control Panel, still open normally.

### Good to know
- To do this, Wander watches the keyboard for Win+E only, while it runs as the default. Other keys are passed on: nothing is recorded or sent.
- When a program running as administrator is in front, Windows keeps Win+E for itself.

## 1.0.0

### Quai is now Wander
- New name, same app. Your settings, labels and Windows options are taken over at the first start.
- [How it works](https://github.com/Skyarz31/wander/blob/main/docs/HOW-IT-WORKS.md): a new page on GitHub.

### Replaces the Windows explorer
- **Always ready**: Wander can start with Windows without a window, and stays near the clock when you close it.
- **Win+E**, This PC, the Recycle Bin and Network open in Wander.
- **Administrator rights asked only once** (optional): a small companion changes protected files and replaces the file windows of administrator programs. A yellow message appears each time. Wander explains it all before Windows asks.

### Faster
- Copying, moving, deleting, the Recycle Bin and searching are all at least twice as fast as in the Windows explorer in our tests, and often 10 times ([measurements](https://github.com/Skyarz31/wander/blob/main/docs/PERF.md)). The disk remains the limit for files that are not in memory.
- Search results follow each letter you type.

### Fixed
- The standalone version (`-autonome.exe`) of 0.3.35 and 0.3.36 did not start when it was alone in its folder.

## 0.3.36

### Added
- **Quai replaces the Windows Open, Save as and Select folder windows of other programs.** When Chrome, Word or any program opens one of these windows, Quai shows its own in its place, in Quai's theme, with its sidebar, address bar and folder view, the program's file types and the file name. Your choice is handed back to the program exactly as usual: it is typed into the Windows window, which is kept out of sight. Several files can be opened at once, and replacing an existing file is asked once, by Quai.
- Nothing is installed in the programs and nothing is written to Windows. It works while Quai is open. **Use the Windows window** (bottom left) gives the window back to Windows, for a program that needs one of its special options. Programs running as administrator keep the Windows window. It can be turned off in Settings › Windows › **Open and Save windows in Quai**.

## 0.3.35

### Fixed
- **Open with** no longer shows the Windows error "This file does not have an app associated with it". Quai asked Windows for its old "openas" action, which Windows 11 answers with that error, even for a simple .txt file.

### Changed
- **Open with is now a Quai submenu**, in Quai's theme: the applications Windows offers for the file, with their icons, the default one first and marked, the others in **Other apps**. **Choose another app…** stays at the bottom, for an application that is not in the list or to change the default one (that picker belongs to Windows).

## 0.3.34

### Changed
- **Programs that open the Windows Explorer themselves now open Quai.** Some programs (launchers, games, installers) run `explorer.exe "folder"` or `explorer.exe /select,"file"` directly, which ignores the default folder handler. While Quai is the default and is running, that Explorer window is closed at once and the folder opens in a Quai tab, with the same file selected. The desktop, the taskbar, Home, This PC, the Control Panel and the Explorer windows already open are never touched, and `explorer.exe` is not changed.
- **Show more options** now shows the full Windows menu in Quai's own style and theme, with every entry (Cut, Copy, Delete, Properties included), instead of the old Windows menu.
- **The sort is remembered per folder**, like in the Explorer. Sorting the Recycle Bin by date no longer changes every other folder: each folder keeps its own sort, by name otherwise.

## 0.3.33

### Changed
- **The right-click menu opens instantly and complete.** The Windows entries (7-Zip, WinRAR, Git, sharing…) no longer arrive a moment later at the bottom: they are under **Show more options**, which opens the full Windows menu, like in the Windows 11 Explorer. Shift+right-click and Shift+F10 open it directly. It is prepared as soon as you press the right button, so it opens without waiting too.

### Fixed
- **Opening a file no application opens** (a `.env`, for example) showed "This file does not have an app associated with it". Quai now shows the Windows "Select an app" picker, like the Explorer.

## 0.3.32

### Changed
- **The right-click menu is complete at once.** The Windows entries (WinRAR, OneDrive, Send to…) used to arrive about a second after the Quai menu. Quai now loads the Windows menu extensions in the background a few seconds after it starts, starts building the entries as soon as the right button goes down, and fills submenus such as "Send to" only when you open them, like Explorer. On a shortcut: 0.9 s → 0.2 s for the first right-click, 0.35 s → 0.13 s for the next ones; on a program: 0.86 s → 0.11 s, then 0.07 s.

## 0.3.31

### Changed
- **You now know when a new version is out.** A message appears once for each new version: click it to see what's new and update. The version next to Settings becomes a filled colored "↑ version" pill instead of a faint label, and stays until you update.
- **Quai looks again every hour** while it is open. Before, it only checked at start, so a Quai left open for days never saw new versions. GitHub is still asked at most every 12 hours, anonymously, and nothing is installed without your click.

## 0.3.30

### Added
- **Quai works with Terminus** (the process manager, version 1.8.0 or later). When Terminus is running, "Close the program" hands the program to Terminus, which closes it like its own "Close process" (protected programs refused, a forced stop always confirmed). Without Terminus, Quai closes it itself, as before.
- **Quai makes sure it is the real Terminus**, not just a program named Terminus.exe. Terminus creates a random 256-bit key on your PC (readable by your Windows account only). Quai asks a fresh random question over a private channel open to your account only, and Terminus must answer with an HMAC of that key. Quai's request to close a program is signed the same way. The key never travels, and nothing goes over the network. The check takes about 15 ms and shows nothing.

## 0.3.29

### Added
- **"Close the program" in the right-click menu** of a program (.exe) that is running, and of a folder a running program was started from. The program is recognized by its file on the disk (the very file you clicked), never by its name: another copy with the same name elsewhere is not it. Quai first asks the program to close, like its own close button, so it can ask you to save; it is stopped by force only if you agree.
- **Never for a program of Windows**: programs from the Windows folder, services and system programs, programs of another account or running as administrator, and Quai itself never get the option.

### Fixed
- **Deleting a running program is explained.** Windows refuses to delete the file of a running program ("access denied"), even for an administrator; Quai used to suggest "Try again as administrator", which could not work. It now says which program is running and why the file is locked, and offers "Close the program", then tries again. The same check is made before deleting (a running program sent to the Recycle Bin would keep running from there), also for a folder that contains one.

## 0.3.28

### Fixed
- **Renaming: a click anywhere else in the window now ends the rename** and keeps the name you typed (like Explorer). Before, a click on empty space or on a part of the window that does not take the keyboard left the rename box open. Esc still cancels.

## 0.3.27

### Changed
- **Click the "OneDrive" title in the sidebar to hide all your OneDrive accounts at once**, and click it again to bring them back. The title stays, with an arrow showing whether the section is open. Holding the title and moving it still reorders the section.

## 0.3.26

### Fixed
- **OneDrive's "Open folder" (notification area icon) now opens Quai** when "Open folders with Quai" is on. OneDrive, like other programs, asks Windows for the "open" action of the folder by name, which went to Explorer. Quai now also sets the "open" and "explore" actions of HKCU\Software\Classes\Directory and Drive (real folders and drives only; Control Panel, This PC… keep Explorer). Turning the option off restores them exactly as before. Applied at the next start of Quai.

## 0.3.25

### Fixed
- Republished 0.3.24: its release was published without its files.

## 0.3.24

### Changed
- **New "OneDrive" section in the sidebar**, with every OneDrive account in it ("Personal", "<organization>"; full name on hover). You can hide an account (right-click › Remove from sidebar, or Show in sidebar) but not the section title, like Favorites or Places; accounts can be reordered inside the section, and the section can be moved like the others.

### Fixed
- **Taken back the 0.3.23 change for the OneDrive icon:** it did not work (OneDrive's "Open folder" still opens Windows Explorer). The keys it added under HKCU\Software\Classes\CLSID are removed at the next start, exactly as recorded.

## 0.3.23

### Fixed
- **OneDrive folders opened from the OneDrive icon now open in Quai** (when "Open folders with Quai" is on). OneDrive opens an account folder through its navigation-pane id instead of its path, which the folder association did not cover, so one of your accounts still opened Windows Explorer. Quai now also adds its "Open with Quai" verb to each OneDrive root of the navigation pane (HKCU, no administrator rights), and removes it exactly when you turn the option off. It is set up again at startup if OneDrive rewrites its keys.

## 0.3.22

### Fixed
- **Every OneDrive account is in the sidebar.** With a personal account and a work or school account signed in, Quai showed only one of them; it now lists each account ("OneDrive - Personal", "OneDrive - <organization>"), read from the OneDrive settings of your session (read only). Long names show in full when you hover them. Each account can be hidden or moved like the other places.

## 0.3.21

### Added
- **"Restart Quai" button in Settings.** As soon as you change a setting, a bar appears at the bottom of the Settings window with a **Restart Quai** button. It closes Quai and opens it again right away, with your tabs. When the change is the language, the bar says a restart is needed to apply it; the other settings already apply at once.
- The Close button of Settings now stays visible at the bottom instead of scrolling with the list.

## 0.3.20

### Changed
- **Sidebar section titles (Favorites, Places, Drives) are no longer clickable:** no highlight when you hover them, and clicking does not select them.
- **You can reorder the sections:** hold a section title with the left button and drop it above or below another section (for example Drives above Favorites). A line shows where it will land, and the order is remembered.

## 0.3.19

### Fixed
- **Hovering the very top of a tab now highlights it** (and shows its close button), like the rest of the tab; the "+" button lights up too. The strip that made the top clickable in 0.3.18 was hiding the hover.

## 0.3.18

### Fixed
- **"Settings" is no longer cut off** at the bottom left of the sidebar: the button and the version badge take less padding.
- **You can click a tab from the very top of the window.** The few pixels above the tabs used to belong to the window's title bar, so a click there did nothing; they now act on the tab (or the "+") right below. The top resize edge is also thinner (3 px instead of 6) to leave more room.

## 0.3.17

### Changed
- **Animations are back.** I had misread your request and turned them off: the window now **opens, closes, minimizes and restores with the Windows animation** (it did not before because the window had no standard frame, which makes Windows skip it), menus, tooltips and drop-downs fade in, and the loading indicators move again. All of it follows the Windows "animation effects" switch.
- When maximized, the window now stops at the taskbar instead of covering it.

## 0.3.16

### Changed
- **New logo colour**: the tile is now pink (the Vice City pink) with a blue quay line, so it stands out on the blue sidebar, in the taskbar and in the file icon.

### Improved
- **Opening and closing without any visible transition**: the window stays invisible until its first frame is drawn and then appears at once, and it vanishes at once when closed (instead of letting Windows play its show / hide animation or showing a half-built window). In my measurements, opening, minimizing, restoring and closing show no intermediate frame.

## 0.3.15

### Added
- **A new logo.** A white folder on a blue tile with a pink quay line, in the colours of the Vice City theme. It is the icon of Quai.exe, of the window **in the taskbar** (there was none before) and in the sidebar, replacing the old "Q".
- **Drag to organise the sidebar.** Hold a place (Desktop, Pictures, OneDrive...) or a favorite and drop it where you want: a line shows where it will land. The "Move up / Move down" menu entries are gone.

## 0.3.14

### Added
- **Organise the sidebar as you like.** Right-click a place (Desktop, Pictures, Videos, OneDrive, Recycle Bin...) to remove it from the sidebar or move it up or down; right-click a favorite to move it up or down. Right-click a title or an empty spot, or use "Show in sidebar", to bring a removed place back (the list includes the Drives section).

### Fixed
- **Untranslated names**: a favorite pointing to a standard folder showed "Desktop" instead of "Bureau". Standard folders (Desktop, Downloads, Pictures, Music, Videos) are now named in your language everywhere (sidebar, tabs, history).

## 0.3.13

### Fixed
- **The "x" of a tab did nothing.** The tab captures the mouse when pressed (to drag it) and swallowed the release meant for the button; the tab now closes on press. The button is also bigger (26 px instead of 20) with a larger cross.

### Improved
- **Folders open and refresh faster**: a Details row is lighter to build and lay out (the rename box, drop highlight, colour label and OneDrive badge are only created when needed, and the row template has fewer layers). Laying out a folder went from about 50-60 ms to about 30 ms in my measurements.

## 0.3.12

### Improved
- **Opening a folder and going back are faster.** The icon and the type name of each kind of file ("Text Document", "File folder"...) used to be fetched from Windows on the interface thread while the rows were being drawn, which was slow in folders holding many different kinds of files. They are now loaded in the background (and the common ones at startup), and the rows fill them in a moment later.
- Rows of the Details view are lighter to build: the cells of hidden columns are only created when the column is shown.
- The built-in benchmark (`--bench`) now also times folder-to-folder navigation.

## 0.3.11

### Fixed
- **Mouse wheel while the selection rectangle is held**: with the left button down you can now scroll the list with the wheel, and the rectangle keeps growing with the content (it also scrolls by itself when you drag past the top or bottom edge). Rows that scroll out of view stay selected or deselected correctly.
- **Going back up to the parent folder**: the folder you came from is now selected and scrolled into view before the first frame is drawn. Before, the parent was drawn at the top for an instant and then jumped, which looked like a glitch and a small delay.

## 0.3.10

### Changed
- **New look for the top of the window**, in the spirit of macOS: everything now floats as rounded cards on the pale blue window. The blue left panel is a rounded card, the toolbar is one white rounded card (blue buttons, fields inset in it, blue view switch, settings gear), the tab is a white pill and the file list is a large rounded card. No more blue slab cut into rectangles.
- **The empty room to the right of the columns is really empty**: no rule between files, no hover and no selection fill there. Clicking and dragging in it draws the selection rectangle.

## 0.3.9

### Fixed
- **Selection rectangle**: you can now select several files by holding the left button on an empty spot and dragging. The empty room to the right of the columns, and under the last file, no longer counts as a file (clicking it deselects, right-clicking it opens the folder menu). Dragging the scroll bar no longer starts a rectangle either.

### Changed
- **New top of the window**: in Vice City the tabs and the toolbar sit on a blue band that continues the blue left panel, with white icons, a white active tab and white fields.
- **Settings are easy to find**: a gear button at the right end of the toolbar, and `Ctrl+,`.

## 0.3.8

### Changed
- **Vice City theme redone again, this time with both colors**: the blue `#395FCE` of the GTA VI logo is the left panel itself (white text), the pink `#FF8395` is the selection and the accents, on a pale blue window with white cards. No dark navy, no neon.
- **Details view**: the name column stops growing at 560 px and Date, Type and Size stay right next to it, instead of being pushed to the far right edge on a wide window.

## 0.3.7

### Changed
- **Vice City theme redone**: the two colors of the GTA VI logo, blue `#395FCE` and pink `#FF8395`, flat on a deep navy (night) or a pale blue-white (day). No more neon and no more purple.
- **No animation anywhere**: the loading skeleton and the progress bars no longer move, whatever the Windows settings are. Opening, closing, minimizing and restoring were already instant (measured: no intermediate frame).

### Fixed
- Possible small delay on every click: WPF's stylus/touch layer, which slows mouse clicks on some PCs, is switched off. Measured in the app: selecting an item takes about 1 ms, opening a 4,800-item folder about 25 ms.
- The title-bar buttons (minimize, maximize, restore, close) now have names for screen readers.

## 0.3.6

### New
- **Quai now tells you why**: when an item cannot be deleted, moved or copied, a window lists each item with the reason, why Windows does that, and what to do. It names the program that has the file open ("Open in Word"), says when the item is protected by Windows itself, or when you do not have the permission (with the owner), and covers full disks, unreachable drives or network shares, names Windows rejects, paths that are too long, OneDrive that is offline and damaged disks.
- **Try again as administrator**: when a missing permission is the cause, the window offers "Try again as administrator…". Windows asks you to confirm (its own prompt), the items are deleted permanently, and Quai refuses to touch the Windows folder, drive roots and profile folders. Nothing is ever elevated without that click.
- Deleting a folder no longer stops at the first item it cannot remove: everything else is deleted and each blocked item is listed.

### Changed
- `Quai.exe` is the application itself again (no launcher, no installer script): download it and run it. `Quai-autonome.exe` carries its own .NET for PCs without the .NET 8 Desktop Runtime.

## 0.3.4

### Changed
- **Clearer OneDrive badges**: the status badges on files and folders are now solid discs with a contrasting symbol, easier to read at a glance in every theme.

## 0.3.3

### New
- **OneDrive status**: in a OneDrive folder, each item shows where it stands: a green check when it is up to date, a cloud when it is online only, a filled check when it is always kept on this device, and sync arrows while it waits to be uploaded. The status bar says "everything is up to date" or "syncing N items", with a thin gauge while OneDrive works. The status is read in the background, so you can keep browsing. Quai only reads it; it never talks to OneDrive and downloads nothing.

### Fixed
- OneDrive folders no longer show a red "problem" mark on their icon (Windows draws it wrongly outside its own Explorer).
- A loading gauge could raise an "unexpected error" the first time it appeared.

## 0.3.2

### Fixed
- **The title-bar buttons work again**: minimize, maximize / restore and close did nothing because no command was attached to them. They now work in every window.

## 0.3.1

### New
- **Independent from the Windows Explorer**: the Recycle Bin and the Network now open inside Quai. The Recycle Bin shows each item's original location and deletion date, with *Restore*, *Restore all*, *Delete permanently* and *Empty Recycle Bin* (buttons above the list, right-click, palette). Drop files on the sidebar's Recycle Bin to delete them. `\\computer` lists a computer's shared folders.
- **Windows places stay in Quai**: `shell:startup`, `shell:appdata`, `shell:RecycleBinFolder` and the rest of the `shell:` places, from the address bar or Run, open as folders in Quai, and so do shortcuts (`.lnk`) that point to a folder.
- **No animations**: windows open, close, minimize and restore instantly, and menus, tooltips and drop-downs appear without any fade or slide. Only the loading indicators move.

### Changed
- Restoring from the Recycle Bin (including `Ctrl+Z` after a delete) no longer goes through the Windows shell: it is faster, never overwrites an existing file (the restored copy gets a "(restored)" suffix), and recreates a missing folder.

## 0.3.0

### New
- **Updates and versions**: a small badge next to Settings tells you when a new release is out. The Versions window lists every release with its size and notes, shows a download bar, and lets you go back to any older version. Downloads are verified (size, SHA-256, version) before anything is replaced.
- **Quick Look**: press `Space` on a file to see it large (images, text, PDF, audio, video). `Left` / `Right` browse the folder.
- **Disk usage analysis**: folders by size, the largest files, and exact duplicate files, from the Tools menu or the palette.
- **Advanced search** (`Ctrl+E`): `type:image`, `ext:pdf`, `size:>10mb`, `date:week`, and `content:word` to search inside text files.
- **Select by pattern** (`Num +` / `Num -`, `Num *` to invert), selection size in the status bar.
- **Back / Forward history**: right-click either button for the list of visited folders.
- **Details view**: optional columns (date created, dimensions, attributes), group by type, date or size, `Ctrl` + wheel zoom in the Icons view.
- **Safer copies**: speed and time remaining, optional checksum verification, and interrupted copies can be resumed after a crash.
- **Much faster file operations**: small files are copied by several workers at once and folders are no longer scanned before the copy starts (10,000 small files: 6.2 s → 2.3 s); permanent deletion runs in parallel (2.3 s → 0.3 s for the same files); the search index fills about four times faster on big trees.
- **New loading indicators**: placeholder rows with a soft sweep while a slow folder is read, a gliding bar while a search index or a transfer is being prepared, and a sheen on progress bars.
- **12 languages**: English, French, Spanish, Portuguese (Brazil), German, Italian, Russian, Polish, Turkish, Korean, Simplified and Traditional Chinese. "System" follows Windows. The most visible texts are translated in every language; anything else falls back to English until it is translated.
- **Settings tooltips**: hover a setting to learn what it does, when and how; the small explanatory texts are gone.
- **Vice City theme** redone with the colors of the game's artwork (dusk purple, flamingo pink, sea teal), no more neon.
- **Closer to Windows Explorer**: open items with a single click, optional confirmation before the Recycle Bin, extra large / large / medium / small icons, "Select none", "Open PowerShell here", and Windows tools in the palette (settings, uninstall a program, map or disconnect a network drive, disk cleanup, optimize drives, device manager and more).
- **Tools menu** in the context menu: checksum, links and junctions, copy path as, open in Visual Studio Code.
- **Workspaces** (saved sets of tabs and panes), pane comparison, custom shortcuts (`keys.json`), portable mode (`portable.txt`), interface size.

### Changed
- The repository, code comments and documentation are now entirely in English.

## 0.2.0

- Four themes: Vice City, System, Light and Dark (a true neutral dark mode).
- Run (the Win+R equivalent) with `Ctrl+Shift+R`, command palette with `Ctrl+K`, search in subfolders with `Ctrl+E`.
- Dual pane (`F3`), preview pane (`Alt+P`), bulk rename, undo and redo, color labels and folder sizes.
- Optional and reversible: open folders with Quai by default, launch at Windows startup. One window per session.
- Performance: a folder of 10,000 files shows in about 17 ms, memory stays around 3-10 MB at rest. Startup is about 360 ms.

## 0.1.0

- First usable version: tabs, breadcrumb, sidebar, Details / List / Icons views, copy / move / delete through a queue with progress, native context menu entries.
