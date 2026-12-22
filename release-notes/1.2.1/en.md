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
