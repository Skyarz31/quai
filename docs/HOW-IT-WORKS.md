# How Wander works

Wander is one `.exe` that takes the place of the Windows explorer. It never modifies `explorer.exe`, sends no data, and every option below can be turned off in **Settings**.

## What it replaces

| When… | Wander… |
|---|---|
| a program opens a folder | opens it, because it is registered as the default for your account |
| you press **Win+E** | takes the key before Windows does (it reacts to this combination only, and records nothing) |
| a program starts the Windows explorer itself | hides that new window, closes it and opens the same folder |
| a program shows an **Open** or **Save as** window | hides it, shows its own, and hands your choice back to the program |

For the last three, Wander must be running. It can start with Windows without a window and stay near the clock. The desktop, the taskbar and the Control Panel stay with Windows.

## Administrator rights (optional)

**Why.** Windows does not let a normal program change protected files, such as those in `Program Files`, or replace the file windows of administrator programs.

**How.** Wander itself stays a normal program. A small companion has the rights and does only that. Wander explains it first, then Windows asks for your authorization **once**. After that, a **yellow message** appears each time the rights are used.

**What it refuses.** The Windows folder, whole drives, your profile folders, and any request that does not come from your Wander.

**The risk.** A malicious program already running on your PC could try to use the companion. If you prefer Windows to ask you each time, leave it off.

## Why it is fast

- **Copying**: many small files are copied at the same time, and a big file is copied in several pieces at once.
- **Recycle Bin**: files are renamed into the Windows bin, which can still list and restore them.
- **Searching**: file names are read by several workers and kept in memory while you type.

See the [measurements](PERF.md).

## What it writes on your PC

| What | Where |
|---|---|
| Settings | `%APPDATA%\Wander` |
| Default for folders, Win+E, start with Windows | your account's registry (`HKCU`), previous values restored when turned off |
| Administrator companion | `C:\Program Files\Wander` and one scheduled task |

To undo everything except your settings, run `Wander.exe --cleanup`.
