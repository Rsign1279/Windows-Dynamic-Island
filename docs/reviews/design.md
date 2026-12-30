# UI/UX review

## Proposed solution

- `DESIGN_SYSTEM.md`: geometry for every state, concentric corners, type, color with computed contrast, icons, wireframes, accessibility rules.
- `Controls/`: tokens, `Ui` factories, and `ProgressLine`, `Capsule`, `Toggle`, `SliderRow`, `SettingRow`, `ConfirmRow`, `SegmentedPicker`, `HotkeyBox`, `Icons`.
- `HomeView`, `NotificationView`, `SettingsView` (12 sections). Home's status line is `HomeStatus` in Core, with tests.
- `NetworkConnections` in Core lists every address Island contacts. A test compares it with the URLs in `src`, so the privacy page cannot go stale unnoticed.

### Tokens changed
- `TextTertiary` #8E8E93 → #98989D: 4.27:1 on a hovered tile failed WCAG AA.
- `TextCaption` 11 → 12: Microsoft's stated minimum.
- `TextButton` has a minimum height instead of a fixed one, or large Windows text would be cut. Disabled buttons are dimmed; before, the disabled color never reached the label.
- Some color fields became properties so that they can follow high contrast. Source compatible.

## Feasibility

Uses only WinUI controls, theme resource overrides and one small `XamlReader` template (`SegmentedPicker`). No packages added.

## What the shell must do

1. Build `SettingsHost`; its documentation says what each callback promises. `DeleteAllData` must really delete what the page names (settings, databases, logs, saved keys) and restart.
2. Set `Tokens.HighContrast` from `Microsoft.UI.System.ThemeSettings` before creating views, rebuild views when it changes, draw `SurfaceOutlineThickness`, and set `Application.HighContrastAdjustment` to `None`.
3. Activate the window when settings open; text fields and shortcut recording need keyboard focus.
4. Keep `ISettingsService.Current` returning the same instance until something changes; the settings page uses that to recognize its own changes.

`Shell.Notify` posts with the priority of a finished task, so `NotificationView` shows the green check only for agent results and a neutral icon for the shell's messages. A severity argument on `Notify` would be better.

## Alternatives rejected

- **Drop-downs and dialogs**: they open in separate windows outside the clipped shape and complicate dismissal. Replaced by segmented pickers and in-place confirmation.
- **Tabs in settings**: twelve sections do not fit in 400 DIPs. A list with pages does, and keeps focus order simple.
- **Committing sliders while dragging**: the size and position sliders move the island under the pointer that drags them.
- **Using the colors of the user's contrast theme**: the brief fixes a black surface. Contrast is met by white text and outlines instead.

## Failure modes

- Settings changed elsewhere while a page is open: the page rebuilds; text typed into an add field is lost.
- A stored value outside a slider's range is shown as it is and kept until the user moves the slider.
- A chosen monitor that is unplugged stays listed as not connected.
- A failed integration change, key save or deletion shows a message; exceptions are logged by type through `ILog`.
- An integration change is not cancelled when the page closes, so another tool's file is never left half written.

## Performance

No timers or loops. Home and settings subscribe only while on screen. Home rebuilds tiles only when music appears or disappears or the text size changes.

## Security and privacy

- The API key goes from a masked field to `IUsageControl.SetKeyAsync`; the field is cleared first and the key is never logged.
- Titles, paths and names from outside are shown as plain text, bounded or trimmed.
- Destructive actions need a second click, with focus starting on Cancel.
- The page says that agent hooks survive "Delete all local data", because they are in other tools' files.

## How validated

- `tools/typecheck.sh` passes. Unit tests cover `HomeStatus` and the network list.
- Every overridden theme resource key was checked by script against `generic.xaml` of the Windows App SDK 2.7.2 for existence and type. This found that `ToggleSwitch` hover and pressed keys are colors, not brushes; a brush there would fail at run time.
- Radio button, toggle and automation peer behavior read in the microsoft-ui-xaml source.
- All icon code points checked by script against Microsoft's list. Contrast and corner clearances computed.
- **Nothing here has been run or seen on Windows.**

## To check on Windows

1. Settings: toggle position and focus ring (the template's spare 12 DIPs are cancelled with a negative margin); slider knob size; scroll bar clear of the bottom right corner; page height changes when moving between sections.
2. Size and position sliders: a click on the track, a drag and arrow keys each commit once, and the island does not run away.
3. Segmented picker: template loads, arrow keys select, one tab stop, the ring is visible on the white segment.
4. Shortcut recording with Alt combinations, with Enter and Space as the starting key, and with a shortcut Island already owns.
5. Home at 100%, 115%, 125% and 225% text size; "Clipboard" is the tightest label (about 52 of 62 DIPs, estimated from Segoe UI metrics).
6. Peek height for one- and two-line titles, with and without detail; text is measured outside the visual tree.
7. Tooltips and the text field context menu appear outside the clipped shape and do not close the island.
8. Narrator: notification read once, setting rows read as name, description and state, progress bars read a percentage.
9. A Windows contrast theme, including a light one.

## Not offered in settings

Every property of `IslandSettings` has a control except `Version`. Pinned apps can be unpinned but not reordered: there is no service for it. There is no file picker for shortcuts; paths are typed. Whether each setting takes effect depends on the owning service.

## Sources

- https://developer.apple.com/design/human-interface-guidelines/live-activities
- https://developer.apple.com/videos/play/wwdc2023/10194
- https://github.com/MicrosoftDocs/windows-dev-docs (segoe-fluent-icons-font.md, typography.md)
- https://github.com/microsoft/microsoft-ui-xaml (RadioButton_Partial.cpp, UIElement_Partial.cpp)
- Microsoft.WindowsAppSDK.WinUI 2.7.2 NuGet package: `generic.xaml`, `Microsoft.WinUI.xml`
- https://www.w3.org/TR/WCAG22/ formulas (from knowledge, not fetched)
