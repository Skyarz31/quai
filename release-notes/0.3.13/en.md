### Fixed
- **The "x" of a tab did nothing.** The tab captures the mouse when pressed (to drag it) and swallowed the release meant for the button; the tab now closes on press. The button is also bigger (26 px instead of 20) with a larger cross.

### Improved
- **Folders open and refresh faster**: a Details row is lighter to build and lay out (the rename box, drop highlight, colour label and OneDrive badge are only created when needed, and the row template has fewer layers). Laying out a folder went from about 50-60 ms to about 30 ms in my measurements.
