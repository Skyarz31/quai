### Changed
- **Vice City theme redone**: the two colors of the GTA VI logo, blue `#395FCE` and pink `#FF8395`, flat on a deep navy (night) or a pale blue-white (day). No more neon and no more purple.
- **No animation anywhere**: the loading skeleton and the progress bars no longer move, whatever the Windows settings are. Opening, closing, minimizing and restoring were already instant (measured: no intermediate frame).

### Fixed
- Possible small delay on every click: WPF's stylus/touch layer, which slows mouse clicks on some PCs, is switched off. Measured in the app: selecting an item takes about 1 ms, opening a 4,800-item folder about 25 ms.
- The title-bar buttons (minimize, maximize, restore, close) now have names for screen readers.
