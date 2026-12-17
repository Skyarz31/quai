### New
- **Quai now tells you why**: when an item cannot be deleted, moved or copied, a window lists each item with the reason, why Windows does that, and what to do. It names the program that has the file open ("Open in Word"), says when the item is protected by Windows itself, or when you do not have the permission (with the owner), and covers full disks, unreachable drives or network shares, names Windows rejects, paths that are too long, OneDrive that is offline and damaged disks.
- **Try again as administrator**: when a missing permission is the cause, the window offers "Try again as administrator…". Windows asks you to confirm (its own prompt), the items are deleted permanently, and Quai refuses to touch the Windows folder, drive roots and profile folders. Nothing is ever elevated without that click.
- Deleting a folder no longer stops at the first item it cannot remove: everything else is deleted and each blocked item is listed.

### Changed
- `Quai.exe` is the application itself again (no launcher, no installer script): download it and run it. `Quai-autonome.exe` carries its own .NET for PCs without the .NET 8 Desktop Runtime.
