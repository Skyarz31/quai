### Faster
- **Moving a big file to another drive**: 3 s instead of 55 s for 10 GB, from an SSD to a hard disk (the Windows explorer: 52 s).

### How it stays safe
- The original is only hidden at first. Wander deletes it once the copy is really on the disk, about a minute later: the space is freed at that moment.
- If the power goes off in between, Wander finishes the move at its next start, or puts the original back if the copy is damaged. [The details](https://github.com/Skyarz31/wander/blob/main/docs/HOW-IT-WORKS.md#big-files-finished-before-the-disk-is).
- For files over 256 MB between two internal drives. The rest works as before.
