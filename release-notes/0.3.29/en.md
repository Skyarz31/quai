### Added
- **"Close the program" in the right-click menu** of a program (.exe) that is running, and of a folder a running program was started from. The program is recognized by its file on the disk (the very file you clicked), never by its name: another copy with the same name elsewhere is not it. Quai first asks the program to close, like its own close button, so it can ask you to save; it is stopped by force only if you agree.
- **Never for a program of Windows**: programs from the Windows folder, services and system programs, programs of another account or running as administrator, and Quai itself never get the option.

### Fixed
- **Deleting a running program is explained.** Windows refuses to delete the file of a running program ("access denied"), even for an administrator; Quai used to suggest "Try again as administrator", which could not work. It now says which program is running and why the file is locked, and offers "Close the program", then tries again. The same check is made before deleting (a running program sent to the Recycle Bin would keep running from there), also for a folder that contains one.
