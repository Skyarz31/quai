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
