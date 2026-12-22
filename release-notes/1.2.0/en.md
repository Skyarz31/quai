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
