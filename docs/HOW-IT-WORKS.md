# How Wander works

Wander is one `.exe` that takes the place of the Windows explorer. It never modifies `explorer.exe`, sends no data, and every option below can be turned off in **Settings**.

## What it replaces

| When… | Wander… |
|---|---|
| a program opens a folder | opens it, because it is registered as the default for your account |
| you open the **Recycle Bin** of the desktop | opens it, because its "Open" action is registered for your account. The icon stays the Windows one |
| you press **Win+E** | takes the key before Windows does (it reacts to this combination only, and records nothing) |
| a program starts the Windows explorer itself | hides that new window, closes it and opens the same folder |
| a program shows an **Open** or **Save as** window | hides it, shows its own, and hands your choice back to the program |
| you **right-click a file, a folder or a shortcut of the desktop** | keeps that click and shows its own menu there. It asks Windows which icon is under the mouse, and gives every other click back untouched: the empty desktop, This PC, the Recycle Bin, a drag with the right button, Shift + right-click |

For the last four, Wander must be running. It can start with Windows without a window and stay near the clock. The desktop itself, the taskbar and the Control Panel stay with Windows.

## Administrator rights (optional)

**Why.** Windows does not let a normal program change protected files, such as those in `Program Files`, or replace the file windows of administrator programs.

**How.** Wander itself stays a normal program. A small companion has the rights and does only that. Wander explains it first, then Windows asks for your authorization **once**. After that:

1. Before it changes files, the companion asks you in **its own yellow window**. One click is good for ten minutes. Windows does not let a normal program click in that window, so only you can answer.
2. A **yellow message** appears each time the rights are used.

**How it starts.** When you open your session, the scheduled task runs for a moment as Windows itself (`SYSTEM`), only to start the companion with your administrator rights and with a clean list of variables. This way, a variable changed by another program cannot load anything into the companion. This step shows no window and ends right away.

**Updates.** The companion is a copy of Wander in `Program Files`, which only Windows can let Wander replace. When it is older than Wander, a message offers to update it.

**What it refuses.** The Windows folder, whole drives, your profile folders, and any request that does not come from your Wander. It does not follow links, and the folders of a request are locked in place while it works.

**The risk.** A malicious program already running on your PC could try to use the companion, for example during the ten minutes after your click. If you prefer Windows to ask you each time, leave it off.

## Why it is fast

- **Copying**: many small files are copied at the same time, and a big file is copied in several pieces at once.
- **Recycle Bin**: files are renamed into the Windows bin, which can still list and restore them.
- **Searching**: file names are read by several workers and kept in memory while you type.

See the [measurements](PERF.md).

## Big files: finished before the disk is

A disk needs time to write a big file: about 50 seconds for 10 GB on a hard disk. Wander does not make you wait for it.

**Copying.** The copy is made in memory, and you can use it at once. Windows writes it to the disk in the background. The original is still there: if the power goes off in the meantime, check the copy or make it again.

**Moving to another drive.** Here the original has to go, so Wander is careful:

1. It copies the file in memory (2 to 3 seconds for 10 GB).
2. It **hides** the original instead of deleting it. For you, the move is finished.
3. The disk writes the copy in the background.
4. Once the copy is really on the disk, Wander deletes the hidden original.

**If the power goes off in between**, Wander looks at both files the next time it starts:

| What it finds | What it does |
|---|---|
| The copy is complete | It finishes the move |
| The copy is damaged or missing | It puts the original back in its place and tells you. A damaged copy goes to the Recycle Bin |
| The copy was changed since | It keeps both files |

**Good to know**
- The space on the first drive is freed about a minute later, not at once.
- The hidden original is next to what you moved, and is called `name.wander-xxxxxxxx.moving`. If you ever remove Wander in the middle of a move, rename it to get your file back.
- This is for files over 256 MB, between two internal drives. Smaller files, USB drives and the network work as before. On the same drive, a move is immediate anyway.

## What it writes on your PC

| What | Where |
|---|---|
| Settings, and their previous version in case the file is damaged | `%APPDATA%\Wander` |
| Default for folders, Win+E, start with Windows | your account's registry (`HKCU`), previous values restored when turned off |
| Moves that are not finished yet | `%APPDATA%\Wander\moving`, emptied when they are |
| Favorites and recent folders in the menu of the taskbar button | Windows' list for your account, not written in portable mode |
| Administrator companion | `C:\Program Files\Wander` and one scheduled task |

**Settings > About > Uninstall…** takes all of it back, in this order: the administrator companion (if you refuse the Windows prompt, nothing changes), your account's registry, your settings if you ticked them, then `Wander.exe` itself. Windows does not delete a running program, so a hidden command line does it a moment after Wander has closed. It refuses to start while files are being copied or moved.

To undo everything except your settings without a window, run `Wander.exe --cleanup`.

## Starting without .NET

Wander is a .NET program, so without the .NET 10 Desktop Runtime none of its own code can run. What Windows starts in `Wander.exe` is a small C++ program, [`src/Starter/starter.cpp`](../src/Starter/starter.cpp), used in place of the launcher of the .NET SDK. It is part of the same file.

1. It looks for .NET with Microsoft's own library (`nethost`) and starts Wander in the same process. When .NET is there, nothing else happens.
2. If .NET 10 is missing, or a part of it was deleted, a small window says so and downloads `https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe`, Microsoft's address for the latest 10.0 (about 60 MB, HTTPS only, nothing about you or the PC is sent).
3. The file is opened only if its signature is valid, in the name of Microsoft Corporation, and leads to Microsoft's own root certificate. It stays locked from that check to the end of the installation, so nothing can replace it in between.
4. Windows asks for your authorization: .NET is installed for the whole PC, by Microsoft's installer. If Windows believes that .NET is still installed although files are gone, the installer repairs it. Wander then checks that the files are really there and, if not, repairs once more (Windows asks a second time).
5. The downloaded file is deleted and Wander opens with the folder you asked for.

Refusing the Windows prompt, or having no Internet, changes nothing on the PC: the window offers to try again or to open Microsoft's page. The tasks of Wander without a window (administrator companion, `--cleanup`…) never install anything. .NET stays on the PC if you remove Wander; you can uninstall it in Windows Settings › Apps.

`src/Starter/build.cmd` with `-DSTARTER_TEST` makes a test build where `STARTER_TEST_MISSING=1` pretends that .NET is missing, and where the installer is downloaded and checked but not started.
