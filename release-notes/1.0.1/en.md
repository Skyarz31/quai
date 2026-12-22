### Fixed
- **Win+E no longer flashes an empty Explorer window** before Wander. Windows 11 keeps a hidden Explorer window ready and showed it whatever the settings said. Wander now takes Win+E itself, so the Explorer does not open at all.
- When a program opens the Explorer itself, that window is made transparent as soon as it is created, then replaced by Wander. The pages Wander does not replace, such as the Control Panel, still open normally.

### Good to know
- To do this, Wander watches the keyboard for Win+E only, while it runs as the default. Other keys are passed on: nothing is recorded or sent.
- When a program running as administrator is in front, Windows keeps Win+E for itself.
