### Fixed
- **Mouse wheel while the selection rectangle is held**: with the left button down you can now scroll the list with the wheel, and the rectangle keeps growing with the content (it also scrolls by itself when you drag past the top or bottom edge). Rows that scroll out of view stay selected or deselected correctly.
- **Going back up to the parent folder**: the folder you came from is now selected and scrolled into view before the first frame is drawn. Before, the parent was drawn at the top for an instant and then jumped, which looked like a glitch and a small delay.
