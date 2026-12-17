### Improved
- **Opening a folder and going back are faster.** The icon and the type name of each kind of file ("Text Document", "File folder"...) used to be fetched from Windows on the interface thread while the rows were being drawn, which was slow in folders holding many different kinds of files. They are now loaded in the background (and the common ones at startup), and the rows fill them in a moment later.
- Rows of the Details view are lighter to build: the cells of hidden columns are only created when the column is shown.
- The built-in benchmark (`--bench`) now also times folder-to-folder navigation.
