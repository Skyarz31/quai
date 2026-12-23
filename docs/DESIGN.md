# DESIGN — visual source of truth

Extracted from **Terminus** (`Desktop/Projets/Terminus`, files `Views/Skin.cs`, `Resources/Skin.xaml`, `Views/MainWindow.xaml`, `Views/RowView.cs`, `Views/ProcessesPage.xaml(.cs)`, `Views/ContextMenuBuilder.cs`, `Views/Badges.cs`). The values below are **exact**. When a value is derived for a component that does not exist in Terminus, it is marked **(derived)**. No new identity is invented.

## General tone

Clean and muted, Apple-inspired. Solid backgrounds (no Mica, no acrylic), cards with large radii, **a single accent** (with a second tone for gradients), very thin discreet rules, segmented controls, translucent hover veils, the system font "Segoe UI Variable". Dark theme first, light as an option. Default palette: "Vice" (blue `#395FCE` and pink `#FF8395`); a "Classic" palette (blue only) as an alternative. Setting: System theme (follows Windows) / Light / Dark.

## Palettes

Each palette has 18 roles. Vice City is a single light palette (the dark Vice night was dropped). The left rail is painted with Accent and uses white text, Accent2 for its selection; file-row selection is Accent2 at 26% opacity.

| Role | Vice City | Vice City (same) | Midnight (classic dark) | Snow (classic light) |
|---|---|---|---|---|
| Bg (window background) | `#E4EBFF` | `#E4EBFF` | `#1C1C1E` | `#F6F6F9` |
| Panel (rail, headers, bars) | `#D3DEFC` | `#D3DEFC` | `#252527` | `#ECECF1` |
| Raised (cards, menus, fields) | `#FFFFFF` | `#FFFFFF` | `#2C2C2E` | `#FFFFFF` |
| Hover (tracks, solid hover) | `#D9E3FF` | `#D9E3FF` | `#3A3A3C` | `#E5E5EB` |
| Line (rule) | `#C3D1F5` | `#C3D1F5` | `#38383B` | `#E0E0E7` |
| LineStrong (window border, menus) | `#97ACE6` | `#97ACE6` | `#545458` | `#C6C6CE` |
| Text | `#101B45` | `#101B45` | `#F5F5F7` | `#1D1D1F` |
| Muted | `#45558F` | `#45558F` | `#A2A2A9` | `#66666C` |
| Faint | `#6071AB` | `#6071AB` | `#8E8E96` | `#74747C` |
| Accent | `#395FCE` | `#395FCE` | `#0A84FF` | `#0071E3` |
| OnAccent | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` |
| Accent2 (gradient end) | `#FF8395` | `#FF8395` | `#0A84FF` | `#0071E3` |
| Danger | `#C23A2E` | `#C23A2E` | `#FF453A` | `#E5372E` |
| Warn | `#A86200` | `#A86200` | `#FFD60A` | `#946F00` |
| Ok | `#1E8A6E` | `#1E8A6E` | `#30D158` | `#248A3D` |
| Thumb (segment pill, switch button) | `#FFFFFF` | `#FFFFFF` | `#636366` | `#FFFFFF` |

Readable variants (contrast of at least 4.5, same values as SZ Uninstaller), in the order Vice City / dark / light: `TFill` (filled buttons) `#395FCE` / `#0868D2` / `#0071E3`; `TLink` (colored text) `#395FCE` / `#6CB4FF` / `#0060C2`; `TDanger` (red text) `#C23A2E` / `#FF6961` / `#D32F26`; `TDangerFill` (red buttons) `#C23A2E` / `#D32F26` / `#D32F26`.

### Derived tints (computed from the palette)

| Key | Dark definition | Light definition |
|---|---|---|
| `TSelect` (selection, active hover) | Accent, alpha 46 | Accent, alpha 26 |
| `TSection` (section band) | Accent, alpha 26 | Accent, alpha 16 |
| `TOverlay` (row hover) | Text, alpha 14 | Text, alpha 9 |
| `TAccentGrad` | horizontal gradient Accent → Accent2 | same |
| `TWarnSoft` / `TOkSoft` / `TDangerSoft` | Warn 46 / Ok 40 / Danger 34 (alpha) | same |
| Secondary / tertiary accent (hover and pressed of an accent button) | Accent alpha 230 / 190 | same |
| Disabled background, disabled accent | LineStrong | LineStrong |
| Veil behind dialogs | black alpha 160 | black alpha 90 |

### Fixed semantic colors (theme-independent)

| Use | Value |
|---|---|
| Critical badge, background / text | `#D13438` alpha 56 / `#E55B5F` |
| Caution badge, background / text | `#E08A00` alpha 56 / `#F0A020` |
| Safe badge, background / text | `#2EA05C` alpha 56 / `#4CC07A` |
| "To check" (purple) bar / tint | `#B85CE0` / alpha 40 |
| "Protected / system" (turquoise) bar / tint | `#30B0C7` / alpha 34 |

Wander reuses the three badges for file states (error, warning, ok) and the turquoise for "system / protected".

## Typography

Family: `Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft JhengHei UI, Malgun Gothic`. Icons: `Segoe Fluent Icons, Segoe MDL2 Assets` (glyphs in the title bar and menu chevrons).

| Use | Size | Weight |
|---|---|---|
| Page title | 24 | SemiBold |
| Tile value (key figure) | 27 | SemiBold |
| Brand in the rail ("Terminus") | 18 | SemiBold |
| Card title (details panel) | 16 | SemiBold |
| Navigation entry, settings row | 14 | Medium |
| Body text (lists, rows) | 14 (WPF-UI default) | Regular |
| Context menu | 13 | Regular (menu title: SemiBold) |
| Dialog window title | 12.5 | SemiBold, Muted color |
| Caption | 12 | Medium, Muted |
| Column header | 12 | SemiBold, Muted (Accent if sorted column); arrow `▲` / `▼` |
| Header sub-line, secondary row text | 10.5 – 11.5 | Regular, Faint (or Muted in a menu) |
| Badge | 11 | SemiBold or Regular |

## Shapes, spacing, shadows

| Element | Value |
|---|---|
| Control radius (WPF-UI `ControlCornerRadius`) | 8 |
| Popup / overlay radius | 12 |
| Dialog radius | 14 (footer: `0,0,14,14`) |
| Card radius (`Card`, `Tile`) | 14 |
| Context menu / submenu radius | 10; menu item: 6 |
| Navigation pill radius | 9; switch: track 9, round thumb |
| Segment track / segment radius | 10 / 8 |
| Badge, "to check" band radius | 8 |
| Clickable chevron radius | 7 |
| Gauge radius | 3 (height 5) |
| Window border | 1 px `LineStrong` |
| Card and field border | 1 px `Line` |
| Separator | 1 px `Line`, margin `14,5` |
| Soft shadow (`SoftShadow`) | blur 20, depth 2, direction 270°, opacity 0.10, black (raised cards only) |
| Page margin | `30, 50, 30, 22` (top 50: leaves room for the floating window buttons) |
| Side rail width | 228 |
| Card (`Tile`) padding | `16,13,16,15` |
| Navigation entry | height 38, margin `10,1`, content `12,0,10,0` |
| Segment | height 28, padding `14,0`; track padding 2, margin `0,0,14,6` |
| Search field | width 260, placeholder, clear button |
| List row | **min. height 30**, 1 px `Line` bottom rule, 22 indent per level, chevron column 24, icon column 26, icon 18 × 18 |
| Data columns | margin `8,0,8,0`; header: left margin 32 for the name |
| Table header | Panel background, vertical padding 6, bottom rule, top rounding `13,13,0,0` |
| Details panel | width 340, left margin 14, `Tile` card, padding `18,16` |
| Context menu | vertical padding 6, item min. height 30, margin `6,0`, content `8,0,10,0`, icon column 26, submenu min. width 170 |

## Components

**Main window.** No drawn title bar: the content fills the whole height, and only the Minimize / Maximize / Restore / Close buttons float at the top right (style `TerminusWindowOverlay`). 1 px `LineStrong` frame; when maximized, a margin equal to the system resize border. `WindowChrome`: `CaptionHeight 40`, `ResizeBorderThickness 6`, `GlassFrameThickness 0`. Starting size 1320 × 800, minimum 940 × 540. Solid `Bg` background, never Mica.

**Dialog windows.** Style `TerminusWindow`: same borders and frame, but a 40 px title bar with `Panel` background, the title centered (12.5, SemiBold, Muted) and the buttons on the right.

**Title bar buttons.** 46 × 40, Segoe Fluent Icons glyphs size 10 (`E921` minimize, `E922` maximize, `E923` restore, `E8BB` close), Muted color. Hover: `TSelect` background + Accent glyph. Pressed: Accent background + OnAccent glyph. Close on hover: Danger background + white glyph; pressed: opacity 0.8.

**Navigation rail.** `Panel` background, 1 px `Line` right rule, full height. At the top: a 30 × 30 brand pill (radius 8, accent gradient) with a 17 Bold `OnAccent` letter, then the name (18 SemiBold) with an 11 margin. Entries: rounded pill (radius 9, height 38). Hover: `TOverlay` veil. Selected: `TSelect` background, Accent text. At the bottom: the "Expert mode" switch (track 32 × 18, thumb 12 × 12, Accent when on), then "About".

**List / table.** A rounded card (radius 14) holds the column header and a virtualized `ListBox` (`Recycling`), extended selection. Rows with a thin bottom rule; hover = `TOverlay` veil overlay; selection = `TSelect` veil. A section stands out with `TSection` and sticks to the top while scrolling (`Raised` background, bottom rule). Sorting happens on header click (Accent text + `▲`/`▼`). Columns are built in code to match the header exactly. "Heat" cells: background tinted yellow → orange → red according to load. A thin colored strip at the left of a row signals a state (purple: to check; turquoise: protected).

**Right-click menu.** `Raised` background, 1 px `LineStrong` border, radius 10, vertical padding 6, **no shadow** (`HasDropShadow False`). Menu header: 24 × 24 icon + SemiBold 13 title + 11.5 Muted sub-line, followed by a separator. Items: Fluent icon 24 (26 column), height 30, radius 6, margin `6,0`. Hover (`IsHighlighted`): **solid Accent background + OnAccent text** (≠ the list veil). Disabled: Faint text, icon at 45%. State check: suffix `  ✓` on the item. Submenu chevron: glyph `E76C` size 10. Rare actions only appear in expert mode.

**Buttons.** Standard: WPF-UI buttons (`ui:Button`) dressed by the palette (`Raised` background, `Line` border, radius 8, Fluent icon 24 to the left of the text). Primary: Accent background, OnAccent text. Danger: `Appearance="Danger"`. **Quiet button (`QuietButton`)** for an action at the end of a row: Muted text, radius 8, on hover `TDangerSoft` background + Danger text; only appears when the mouse is over the row or it has focus.

**Segmented control.** Track with `Hover` background (radius 10, padding 2); segments height 28, radius 8, Muted Medium text. Hover: Text color. Active: `Thumb` background, SemiBold Text.

**Search field.** `ui:TextBox`, width 260, placeholder, clear cross; `Line` border, focus: Accent border. Toolbar in a `WrapPanel`, items spaced 14 px between groups and 6 px under each line.

**Scroll bars.** 12 px overlay strip, thumb `Faint` at 55 %, 4 px wide at rest and 8 px under the mouse (120 ms). The Details columns stop 14 px before the edge so the bar never covers a size.

**Accent color.** `Accents.Over` lays the user's color over a theme and moves it until white text on it has a contrast of 4.5. Vice City turns to the chosen hue as a whole.

**Motion.** `Motion.Enter` / `Leave` / `CrossFade`: 120 to 260 ms, ease out, never in the way of the content, off when Windows animations are off.

**Tooltips.** WPF-UI tooltip, system font (global override of `TextElement`, `TextBlock`, `ContextMenu`, `MenuItem`, `ToolTip`); no custom style, colors inherited from the overridden theme keys (`Raised` background, `Line` border, Text text). A tooltip explains the "why" (e.g. the "to check" badge).

**Badges.** Pill with radius 8, padding `8,1,8,2`, text 11; colors: see *Fixed semantic colors*.

**Cards and tiles.** `Card`: `Raised` background, 1 px `Line` border, radius 14. `Tile`: same + padding `16,13,16,15`. `TileShadow`: adds the soft shadow. **Gauge**: height 5, radius 3, `Hover` track, accent gradient fill.

**Mini chart (sparkline).** Height 54 in a card, 12 caption underneath (stroke color not recorded: check `Views/Sparkline.cs` if needed).

## Animations

Terminus: soft fades and zooms, `QuinticEase` / `CubicEase` `EaseOut`.

| Animation | Terminus duration | Value **kept for Wander** |
|---|---|---|
| Page / card appearance (fade 0 → 1, 6 px slide) | 180 – 260 ms | **≤ 150 ms** |
| Minimize to the taskbar (zoom 1 → 0.9 + fade, `CubicEase` `EaseIn`) | 160 ms | 150 ms |
| Maximize / restore (zoom 0.94 → 1 + fade) | 280 ms | 150 ms |
| Chevron rotation (single click, `CubicEase` `EaseOut`) | 60 – 180 ms, adapted to the click rate, none under 110 ms | 60 – 150 ms, same rules |
| Context menu delay (hovering a submenu) | 120 ms | 120 ms |

Rules: **no animation blocks the interface or the list**; the animation adapts to the user's pace and never the reverse. Since 0.3.17 windows open, close, minimize and restore with the standard Windows animation (it needs the standard window styles, see ARCHITECTURE), menus, tooltips and drop-downs fade in, and the loading indicators (placeholder rows, gliding or sweeping bars) move. Everything stops if Windows says "reduce animations" (`SystemParameters.ClientAreaAnimation` is `false`).

## Components absent from Terminus, derived in the same language

All **(derived)**. No color, radius or shadow is added outside the values above.

| Component | Derivation |
|---|---|
| **Tab bar** | `Panel` background, height 40 (same as the Terminus title bar). Tab = pill with radius 9 (like navigation), height 30, margin `2,0`. Hover: `TOverlay`. Active: `Raised` background + 1 px `Line` border + SemiBold Text (like the active segment, which takes `Thumb`). "×" button 18 × 18 radius 6, visible on hover, hover `TDangerSoft` + Danger (like `QuietButton`). "+" button 30 × 30, glyph `E710`. Reordering: drag the tab; indicator = 2 px Accent rule. The window buttons float on the right, the drag area of the bar stays free. |
| **Breadcrumb** | `Raised` field, height 34, radius 8, 1 px `Line` border. Segments = pills with radius 6 (hover `TOverlay`), separated by a thin chevron (the `RowView` arrow: `M 0,0 L 5,5 L 0,10`, stroke 1.9, Muted). On click in the free space (or `Ctrl+L` / `Alt+D`): becomes a text field, Accent border. Autocompletion = a Terminus-style context menu. |
| **Side tree** | In the rail (width 228, `Panel` background). "Favorites" / "Drives" sections with a 12 Medium Muted caption, margin `22,…`. Entries like the navigation ones (height 32 instead of 38 to fit more rows, radius 9). Indent 14 per level, chevron identical to `RowView`'s (rotation 0° → 90°). Drag and drop: 2 px Accent rule between two favorites, or `TSelect` background on a target folder. Disk space gauge: `Gauge` component (height 5) under the drive name, turns Danger above 90%. |
| **Preview pane** | `Tile` card on the right, width 340 (like the details panel), padding `18,16`. 16 SemiBold title, Muted subtitle. Fields as a 96 / `*` grid. The image is drawn in a card with radius 10. |
| **Dual pane** | Two `Card`s side by side, separated by 14 px of `Bg`. The active pane has a 1 px Accent border (instead of `Line`). |
| **List / Icons views** | Same rows and same hover / selection veil. Icons view: 96 × 96 cells (radius 10), 48 thumbnail, name centered on 2 lines (12), selection = `TSelect` background + 1 px Accent border. |
| **Selection rectangle** | `TSelect` background, 1 px Accent border, no rounding. |
| **Color labels** | 7 dots of 10 × 10: red `Danger`, orange `#E08A00`, yellow `Warn`, green `Ok`, blue `Accent`/`#395FCE`, purple `#B85CE0`, gray `Faint`. The colors come from the Terminus palette (no new tint). Shown in the Name column, before the icon. |
| **Command palette (`Ctrl+K`)** | Centered dialog, width 560, `Raised` background, 1 px `LineStrong` border, radius 14; field at the top (height 44, no border, 14 text), `Line` rule, results list (34 rows, hover `TOverlay`, selection `TSelect`); shortcut on the right in `Faint`. `Smoke` veil behind (alpha 160 / 90). |
| **Operation queue** | Floating `Tile` card at the bottom right (width 340, margin 22): 14 SemiBold title, 5 px `Gauge` with accent gradient, speed and time left in 12 Muted, quiet Pause / Cancel buttons. On failure: `Danger` badge. |
| **Conflict dialog** | `TerminusWindow`-style window: two rows (source / destination) with icon, size, date; buttons "Replace", "Skip", "Keep both" + an "Apply to all" check box. Primary button = Accent. Never an option that deletes without saying so. |
| **Permanent deletion dialog** | Derived from `ConfirmKillWindow` (not re-read in detail): title, item names, `Danger` button, secondary button as default (focus on "Cancel"). Never a "don't ask again" box. |
| **Status bar** | Bottom of the window, height 28, `Panel` background, `Line` top rule, 12 Muted text: "12 items · 3 selected · 4.2 MB". |
| **Density** | Comfortable (default) = 30 row like Terminus. Compact **(derived)** = 26 row, 16 icon, 13 text. |
| **Versions window** (v0.3) | Dialog with a header (installed version, status line, "Check for updates" button) and a scrolling list of `Tile` cards, one per release: version in 15 SemiBold, "Installed" / "Latest" badges (pill, 1 px outline in `Ok` / `Accent`), date and download size in 12.5 Muted, a chevron that unfolds the notes (Markdown-lite view), and a button on the right (Accent for an update, standard for a rollback or reinstall). While downloading, the button turns into a 6 px `Gauge`, "done / total · speed" in 12 Muted and a cancel button. |
| **Update badge** (v0.3) | Beside "Settings" at the bottom of the rail: the version in 12.5 Faint; when a newer release exists, an up-arrow glyph and the new version in SemiBold Accent. No pop-up, no dot elsewhere. |
| **What's new pop-up** (v0.3) | Shown once, the first time a version starts after an update: dialog (width 560) with the notes of this very version in the app language, "All versions" and "Close" buttons. |

## Application rules

1. Every color comes from a `T…` key (`TBg`, `TPanel`, `TRaised`, `THover`, `TLine`, `TLineStrong`, `TText`, `TMuted`, `TFaint`, `TAccent`, `TOnAccent`, `TAccent2`, `TDanger`, `TWarn`, `TOk`, `TThumb`, `TSelect`, `TSection`, `TOverlay`, `TWarnSoft`, `TOkSoft`, `TDangerSoft`, `TAccentGrad`). No color is hard-coded in a screen.
2. A single accent visible at a time. The second tone (`Accent2`) is only used in gradients (logo, gauges).
3. WPF-UI colors are **overridden one by one** so that all its controls follow the palette (see `Skin.Apply` in Terminus, 150 lines: backgrounds, rules, texts, states, shapes). Wander uses the same mechanism.
4. List hover = veil; menu hover = solid Accent background; destructive hover = `TDangerSoft` + Danger text.
5. Nothing but text, Fluent icons and rules: no heavy shadows, no gradients outside the logo and gauges.

## Wander themes

Four choices, in Settings → Appearance, shown as miniature windows drawn with the real colors of each theme (`SettingsDialog.Preview`):

| Theme | Palette | Description |
|---|---|---|
| **Vice City** | Vice night (Terminus) | Light theme built on the two colors of the GTA VI logo: blue `#395FCE` (the left rail, a floating rounded card with white text, plus every active element: view switch thumb, nav glyphs) and pink `#FF8395` (selection, gradients), on a pale blue window with white cards. Flat, never neon, never dark navy. |
| **System** | Dark or Light | Follows the Windows application theme live. |
| **Light** | Snow | A very light neutral gray, blue accent `#0071E3`. No Vice City tint. |
| **Dark** | Midnight | A true dark mode: neutral gray/black (`#1C1C1E`), blue accent `#0A84FF`. **Not** a darkened Vice City. |

The Terminus "Vice day" palette is no longer offered (replaced by Light).
