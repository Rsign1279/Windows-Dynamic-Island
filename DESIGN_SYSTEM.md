# Design system

How ISLAND looks and is laid out. Values live in `src/Island.App/Controls/Tokens.cs`; views use tokens, not literals.
All sizes are DIPs at scale 1.0 and 100% Windows text size. Motion is specified in `docs/MOTION.md`.

## Principles

1. **One black shape.** The surface is pure black with no border, blur, gradient or shadow of its own. Color belongs to content: artwork, status, provider bars.
2. **As small as the content allows.** Every state is only as wide and tall as what it shows. No empty "forehead" above content.
3. **The same thing stays in the same place.** What sits left in compact sits top left in expanded; numbers stay right. Content moves, it is not replaced.
4. **Real state or nothing.** Compact shows information, not a logo. When there is nothing to say, the island is dormant.
5. **Interruptions are earned.** Only things the user must act on open the island by themselves (see the priorities in `ActivityModel.cs`).
6. **On is white.** Selected, switched on, filled: white with black content. Status colors mean status only.

## Geometry

| State | Size | Corner radius | Content inset | Used for |
|---|---|---|---|---|
| Dormant | 120 × 10 | 5 (pill) | none | nothing active; hover target only |
| Compact | 180–300 × 36 | 18 (pill) | 8 to a thumb or icon, 12 to text | ongoing activity |
| Hover | compact + 12 × + 4 | 20 (pill) | grows with the pill | pointer over compact; feedback only, no new content |
| Satellite | 36 × 36, 8 from the pill | 18 (circle) | 16-DIP glyph centered | a second ongoing activity |
| Peek | 360 × 64 or more | 26 | 16 | a message, a finished task, a warning |
| Expanded | 400 × up to 460 | 32 | 20 | a panel the user opened, or an approval |

- Heights between a pill and a panel look like a mistake: a Peek or Expanded panel is never shorter than twice its radius plus 12 (64 and 76).
- Panels take the height of their content, up to 460, then scroll.
- The minimum target is 32 × 32; primary media controls are 36 or larger.

### Concentric corners

A rounded shape near a corner of the island has a radius of *outer radius − inset* (`Tokens.Concentric`), so the black margin around the corner stays even.

| Outer | Inset | Inner radius | Example |
|---|---|---|---|
| 32 | 20 | 12 (`InnerRadius`) | buttons and tiles inside a panel |
| 32 | 12 | 20 | home tiles, the hover shape of full-width rows |
| 26 | 16 | 10 | buttons inside Peek |
| 10 | 2 | 8 | segment inside a segmented picker |

Shapes that are not concentric need at least 4 DIPs to the curve. Checked: the 24-DIP, radius-6 artwork thumb has 3.5 at an inset of 6 and 4.8 at an inset of 8, so its inset is 8. Square text corners at an inset of 20 in a panel have 15.
Content that scrolls stops 16 above the bottom edge, and the scroll bar keeps 8 from the right edge, or the corner would cut it.

### Wireframes

```
Dormant                     ▁▁▁▁▁▁▁▁▁▁▁▁                          120 × 10

Compact, music              (▣ ·················· ▂▅▃▇)            thumb 24, waveform right
Compact, status             (◆  2 approvals waiting   )            icon 14, text 13 semibold
Compact + satellite         (▣ ············ ▂▅▃▇)  (◆)            8 between

Peek, notification          ╭──────────────────────────────╮
                            │  ⓘ  Title, 13 semibold        │      icon 20, gap 12
                            │     Detail, 12, up to 3 lines │      64 or taller
                            ╰──────────────────────────────╯
Expanded, home              ╭──────────────────────────────╮
                            │  Nothing active            ⚙ │      header 32
                            │   ♪     ◆     ▤     ▢    ⋯   │      tiles 64 high, radius 20
                            │ Music Agents Usage Files      │
                            ╰──────────────────────────────╯      400 × 128
Expanded, music             ╭──────────────────────────────╮
                            │ ▣▣  Title                     │      artwork 40, radius 12
                            │ ▣▣  Artist                    │
                            │          ▂▅▃▇▅▂               │
                            │ ━━━━━━━━━━━●───────────────   │      line 4, accent from artwork
                            │ 1:12                    -2:08 │
                            │          ◀◀  (▮▮)  ▶▶         │      36 / 44 / 36
                            ╰──────────────────────────────╯
Expanded, approval          ╭──────────────────────────────╮
                            │ ◆ Agent requires attention (1 pending)
                            │ Claude Code · project         │
                            │ Sentence about the request    │
                            │ [ Review request ][ Open session ]    equal buttons, radius 12, gap 8
                            ╰──────────────────────────────╯
Expanded, settings          ╭──────────────────────────────╮
                            │ ←  Clipboard               ✕  │      header 52
                            │ Clipboard history       ( ●) │      rows 40 or taller, 12 apart
                            │ Keep for              7 days │
                            │ ━━━●──────────────────────── │
                            ╰──────────────────────────────╯      400 × 180–460
```

Hover is not a value of `IslandSize`; the shell applies it to compact. The compact view must not reflow for it.

## Type

Segoe UI Variable, falling back to Segoe UI. Digits that change in place use tabular figures (`Ui.Number`).

| Token | Size | Weight | Use |
|---|---|---|---|
| `TextTitle` | 15 | Semibold | one per panel |
| `TextBody` | 13 | Regular; Semibold for names, titles and buttons | everything else |
| `TextCaption` | 12 | Regular; Semibold in capsules and section headers | descriptions, times, labels |

12 is the floor: Microsoft's guidance gives 12 regular and 14 semibold as minimums. Our 13 semibold is a deliberate deviation, chosen because the panels are small. Three sizes and two weights are enough for hierarchy; add neither.

## Spacing

4-DIP grid: 4, 8, 12, 16, 20, 24 (`S1`–`S6`). Related lines 2–4, elements in a row 8–12, rows in a panel 12, panel margin 20.

## Color

Contrast ratios computed with the WCAG 2.2 formula and rounded down. Text needs 4.5, controls 3.

| Token | Value | Surface #000000 | Fill #1C1C1E | FillHover #2C2C2E | FillPressed #242426 |
|---|---|---|---|---|---|
| TextPrimary | #FFFFFF | 21.00 | 17.01 | 13.93 | 15.49 |
| TextSecondary | #AEAEB2 | 9.49 | 7.69 | 6.30 | 7.00 |
| TextTertiary | #98989D | 7.31 | 5.92 | 4.85 | 5.39 |
| Attention | #FF9F0A | 10.21 | 8.27 | 6.77 | 7.53 |
| Danger | #FF6961 | 7.44 | 6.03 | 4.94 | 5.49 |
| Success | #30D158 | 10.38 | 8.41 | 6.89 | 7.66 |
| Info | #64B5FF | 9.59 | 7.77 | 6.36 | 7.07 |
| Outline | #6E6E73 | 4.14 | 3.35 | 2.74 (do not use) | 3.05 |
| Track | #3A3A3C | 1.85 | 1.49 | 1.22 | 1.36 |

- TextTertiary was #8E8E93, which gave 4.27 on a hovered tile and failed AA.
- `Track` is the empty part of a read-only bar. It is decorative: the percentage is always written next to it. Interactive tracks and switches that are off use `Outline`.
- Capsules put the status color on a 20% tint of itself: Attention 7.64, Danger 5.92, Success 7.77, Info 7.22.
- White on `Info`, `Attention` or `Success` fails (2.2 for `Info`). Solid status fills need black text.
- Colors taken from artwork are lightened by the palette extractor before they reach a view.
- Color never carries meaning alone: state is also written or has its own icon.
- Disabled controls are drawn at 40% opacity.

## Icons

Segoe Fluent Icons, in `Controls/Icons.cs`. Every code point was looked up in Microsoft's glyph list. Sizes: 10 (chevrons, small close), 14–16 (inline), 20 (home tiles, messages). Icons do not scale with Windows text size because they sit in fixed targets.

| Use | Name | Code | Use | Name | Code |
|---|---|---|---|---|---|
| Home | Home | E80F | Close | ChromeClose | E8BB |
| Music | MusicNote | EC4F | Back | Back | E72B |
| Agents | Robot | E99A | Open externally | OpenInNewWindow | E8A7 |
| Usage | AreaChart | E9D2 | Search | Search | E721 |
| Files, folder | Folder | E8B7 | Delete | Delete | E74D |
| Clipboard | Paste | E77F | Pin, unpin | Pin, Unpin | E718, E77A |
| Apps | AllApps | E71D | Copy | Copy | E8C8 |
| Settings | Settings | E713 | Refresh | Refresh | E72C |
| Play, pause | Play, Pause | E768, E769 | Information | Info | E946 |
| Previous, next | Previous, Next | E892, E893 | Warning | Warning | E7BA |
| Volume, muted | Volume, Mute | E767, E74F | Error | Error | E783 |
| Document | Document | E8A5 | Done | Completed | E930 |

ISLAND uses no logos of the products it connects to; they are named in text.

## Controls

| Control | Notes |
|---|---|
| `Ui.TextButton` / `SmallButton` | gray fill; equal widths side by side, or as wide as the label at the end of a row |
| `Ui.IconButton` | the name is both tooltip and accessible name |
| `Toggle.Create` | off: outline and gray knob; on: solid white, black knob |
| `SliderRow` | commits on release, because the island may move or resize under the pointer |
| `SegmentedPicker` | up to four short options, or a list. Replaces drop-downs |
| `SettingRow`, `ConfirmRow` | title, description, control; deleting asks once, in place |
| `ProgressLine` | reports its percentage to screen readers |
| `Capsule` | short status text, at most two words |
| `HotkeyBox` | records a real key press |
| `Ui.Scroll`, `Ui.TextField`, `Ui.SecretField` | WinUI controls in our colors |

No drop-downs, dialogs or flyouts inside the island: they open in windows of their own, outside the clipped shape, and can make the island think it lost focus. Text fields keep the standard context menu.

WinUI controls are restyled by overriding theme resources on the control (`Ui.Override`). Check the key's type in WinUI's `generic.xaml` first: nine `ToggleSwitch…` keys are colors, the rest brushes, and the wrong type fails at run time.

## Motion

Springs come from `Island.App.Motion`; see `docs/MOTION.md`. What design asks of them:

- The surface leads, content follows. Expanding may overshoot slightly; contracting may not.
- Anything can be interrupted and continues from where it is.
- Fades never overshoot. Hover feedback is below 6% scale.
- Reduced motion replaces movement with cross-fades and stops decorative loops; it hides no information.

## Accessibility

- **Keyboard.** Everything works with Tab, arrows, Enter, Space and Escape. A picker is one tab stop. Escape goes back one level, then closes. After navigation, focus lands on the back button or on the row it came from.
- **Focus** is a 2-DIP white ring with a black inner line, inside the control's bounds so that neither the island's edge nor a scroller cuts it.
- **Screen readers.** Interactive elements have names. WinUI panels and borders have no automation peer, so a name set on one is never read; give the panel a peer (`GroupPeer`) or name the control inside. Messages are polite live regions (`Ui.Announce`) and never take focus.
- **High contrast.** The shell sets `Tokens.HighContrast` from `Microsoft.UI.System.ThemeSettings` before building views and rebuilds them when it changes. The surface stays black and gets a 2-DIP white outline (`SurfaceOutlineThickness`), filled controls a 1-DIP outline, and gray text becomes white. The shell should also set `Application.HighContrastAdjustment` to `None`, otherwise WinUI paints its own boxes behind text. The colors of the user's contrast theme are not used; this is a known limit.
- **Text size.** Text follows the Windows setting (100–225%). Rows and buttons use minimum heights; views with a computed height use `Ui.MeasureText` or `Ui.TextScale`. Compact stays 36 high and cuts text with an ellipsis; the full text is in the expanded state.
- **Time.** A message that needs a decision does not disappear by itself.

## Wording

Sentence case, plain words, no exclamation marks. Buttons say what happens: "Clear history", not "OK". Errors say what went wrong and what to do. Name the thing, not the technology: "Coding agents", not "MCP hooks".

## Do and do not

| Do | Do not |
|---|---|
| Remove words until the panel is smaller | Add a caption to explain a control |
| Group with space | Group with borders, cards on cards or separators everywhere |
| One accent per panel, from its content | Accent colors for decoration |
| Say "Not found on this PC" | Show a disabled control without a reason |
| Reserve red for failure and deletion | Red for "off" or "stop" |

## Background

The behavior follows public guidance for compact live-status overlays; no assets, fonts or product names from it are used in the app.
Sources: [Live Activities, Human Interface Guidelines](https://developer.apple.com/design/human-interface-guidelines/live-activities) (presentations, even margins and concentric placement, content-driven height, 36.67-pt compact height), [Design dynamic Live Activities, WWDC23](https://developer.apple.com/videos/play/wwdc2023/10194) (concentric shapes, stable relative placement, no in-between heights), [Segoe Fluent Icons](https://github.com/MicrosoftDocs/windows-dev-docs/blob/docs/hub/apps/design/iconography/segoe-fluent-icons-font.md).
