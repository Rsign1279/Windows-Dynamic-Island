# ADR 0002: Overlay window and hit testing

Status: accepted, with corrections to the spike · 2026-12-30

## Decision

One topmost tool window of fixed size per island, transparent, with one rounded-rectangle geometry used both as the black
shape and as the content clip. `SetWindowRgn` limits input to the island. The window is not layered. The HWND moves or
resizes only when the monitor, DPI, scale or offset setting changes, never as part of an animation.

Rejected ways to pass clicks through:
- `HTTRANSPARENT` reaches only windows of the same thread.
- `WS_EX_LAYERED | WS_EX_TRANSPARENT` passes everything through, so it has to be toggled by polling the cursor.
- Resizing the HWND each frame causes a layout pass each frame.

## Three defects in the spike as proposed

### 1. The region must cover overshoot, not only the start and end shapes

An underdamped spring travels past its target. From rest the overshoot is 2.8% of the travel at damping 0.75, 4.6% at 0.7
and 9.5% at 0.6, and more when a morph is interrupted while moving. A region that is only the union of start and end cuts a
flat edge into the pill at the peak.

- When a morph starts: region = current region ∪ target shape, grown by the predicted overshoot plus 2 px.
- When the last morph settles: region = target shape plus 2 px.
- So a morph costs two `SetWindowRgn` calls. Do not update the region every frame: each call sends `WM_WINDOWPOSCHANGING`
  and `WM_WINDOWPOSCHANGED`, and is not synchronized with the compositor.
- An interruption starts from the current region, because the UI thread cannot read an animated value back.
- Give each morph a generation number. Shrink the region only if the finished batch belongs to the newest one; otherwise a
  replaced animation shrinks it in the middle of the next morph.
- During a morph the larger region also takes clicks. Settling should therefore take well under a second.

### 2. The window still has a 3 px frame, and it is visible

Measured in the windows-2025 screenshots. When the region reaches the top of the window, a solid white line 3 px high and
about 440 px wide appears above the island. All content is also shifted by (3, 3): a pill drawn at y = 8 appears at y = 11.
The size matches a standard fixed window frame, so the likely cause is a frame that survives the style change. The spike
sets styles without `SWP_FRAMECHANGED`, which Win32 requires. The cause is inferred; the pixels are measured.

- After changing styles call `SetWindowPos` with `SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED`.
- In the window subclass return 0 for `WM_NCCALCSIZE` when `wParam` is TRUE, so the client area is the whole window.
- Test on Windows that the client origin equals the window origin and both sizes match. Then set the region to the whole
  window and check that the top rows show the desktop.

### 3. The region is relative to the window, and its right and bottom edges are exclusive

Because of the 3 px shift, the spike's region cut the right and bottom edges of the compact pill. The screenshot shows
jagged, unsmoothed edges there and smooth ones at the top left. The pill is 47 px high instead of 48.

- Convert client to window coordinates before building the region, even after defect 2 is fixed.
- Work in physical pixels. Round left and top down, right and bottom up, then add the 2 px margin. Pass right + 1 and
  bottom + 1 to `CreateRoundRectRgn`, and use a corner radius that is larger by the same margin.
- The system owns the region after a successful call. Delete it only when the call fails.

## Window setup, in order

1. `new Window()`, then an `OverlappedPresenter` with no border or title bar and every resize option off. Do not call
   `Window.Activate()`.
2. Extended styles `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, style `WS_POPUP`, then `SWP_FRAMECHANGED`.
3. `DWMWA_BORDER_COLOR` = `DWMWA_COLOR_NONE`; `DWMWA_WINDOW_CORNER_PREFERENCE` = do not round.
4. Subclass the window: `WM_ERASEBKGND` fills with black (zero alpha), `WM_NCCALCSIZE` as above, `WM_MOUSEACTIVATE` returns
   `MA_NOACTIVATE` unless the visible view needs the keyboard. Keep the delegate in a static field.
5. A custom `SystemBackdrop` that sets a zero-alpha `Windows.UI.Composition` color brush. This needs a system
   `DispatcherQueue` on the thread. `DwmEnableBlurBehindWindow` with an off-screen region; delete that region afterwards,
   because the caller owns it (the spike leaks it). WinUIEx ships the same technique.
6. Position, set the region, then `ShowWindow(SW_SHOWNOACTIVATE)`.

## Risks and required mitigations

| Risk | Mitigation | Basis |
|---|---|---|
| **A click takes focus from the user's app.** `WS_EX_NOACTIVATE` stops activation by click, but `SetFocus` on a child window activates its parent. Whether WinUI does this on a press is unknown; the spike never clicked. | `AllowFocusOnInteraction = false` on every control that does not need typing. Windows test: `SendInput` a click on play/pause and check that `GetForegroundWindow` did not change. | Win32 docs; behavior untested |
| **Typing does not work** in launcher and clipboard search, for the same reason. | On open by hotkey or click, remember the foreground window, call `SetForegroundWindow`, then focus the box. On close, restore the earlier window only if the island is still in front. Windows may refuse; then leave the panel open and usable by mouse. | Win32 docs; WinUI restores focus on `WM_ACTIVATE` |
| **An interrupted spring loses its speed.** `InitialVelocity` defaults to 0 and nothing documents a carry-over. | Keep a CPU model of each spring in Core and pass its velocity as `InitialVelocity`. Leave `InitialValue` unset: the documented default is the current value, so position cannot jump even if the model is wrong. | API docs. The model's reading of `Period` must be checked against captured frames |
| **A flyout, tooltip or context menu is cut off** by the region and the clip. | `ShouldConstrainToRootBounds = false`, which uses a separate window, plus `IShellNavigator.HoldOpen`. Do not use `ContentDialog`; confirm inside the panel. | WinUI docs, supported since 1.4 |
| **Invisible content takes input.** A composition clip does not affect XAML hit testing. | `IsHitTestVisible = false` on a view as soon as it starts to leave. | Judgment |
| **Full-screen apps.** A visible topmost window can push a game out of independent flip and add latency. | Hide with `SW_HIDE`, not opacity 0. Detect with a `SetWinEventHook` on foreground changes: compare the foreground window with its monitor, and read `SHQueryUserNotificationState`. For `ShowUrgentOnly`, stay hidden while the state is `QUNS_RUNNING_D3D_FULL_SCREEN`. | DXGI and shell docs |
| **Another topmost window covers the island.** No window can always win. | Re-apply `HWND_TOPMOST` with `SWP_NOACTIVATE` on a foreground change. No timer. | AppWindow docs |
| **DPI or monitor change.** WinUI resizes the HWND to the suggested rectangle on `WM_DPICHANGED`. | Afterwards recompute size, position and region from `GetDpiForWindow` and stop running springs at their target. When changing monitor: move first, then size. Also handle `WM_DISPLAYCHANGE`, and fall back to the primary monitor when the saved one is gone. | WinUI source, Win32 docs |
| **Explorer restarts.** The tray icon is lost and the z-order may change. | Handle the registered `TaskbarCreated` message: add the icon again, re-apply topmost. A message-only window does not receive it. It is also sent when the primary monitor's DPI changes, so make the handler repeatable. | Win32 docs |
| **Drag and drop when elevated.** Drops from Explorer are blocked, and WinUI drag and drop has failed inside elevated apps (issue 7690, last reported open). | Manifest stays `asInvoker`. The installer must start the app as the normal user. If the process is elevated, say on the shelf that dropping is unavailable. | Microsoft docs; issue seen through a search summary |
| **Dropping on a small pill.** The drop target is only the region. | Expand on `DragEnter` and grow the region first. Take `HoldOpen` until `Drop` or `DragLeave`. Test with a real Explorer drag. | Judgment |
| **XAML drag and drop does not work on this window.** `AllowDrop` compiled and ran, but no window in the chain had a registered drop target, so Explorer saw nothing to drop on. | `FileDropTarget` registers an OLE drop target on the window itself. | Traced on both runners |
| **A fullscreen window is missed.** `GetForegroundWindow` can still return 0 while Windows announces the new window in front, and no second event follows. | Use the window that the event names. | Traced on both runners |
| **Idle GPU use.** | No endless animation on a settled island. Stop views in `Deactivate`. | ADR 0001 |

## Tests this decision depends on

On the Windows runner: client and window rectangles match · top rows are transparent · a click inside does not change the
foreground window · a click just outside reaches a window underneath · a drop opens the shelf · ten interruptions 80 ms apart
end at the target with the settled region · the region is never smaller than the pill in captured frames.

By hand on a Windows 11 client, because the runner cannot do it: 125%, 150% and 200% scaling, two monitors with different
scaling, a full-screen game, Explorer restart, virtual desktops.

The windows-11-arm runner first needs its privacy setup page dismissed. Until then its UI tests prove nothing. A test
should fail when the pill is not in the screenshot.

## Sources

- https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/docs/sdk-api-src/content/winuser/nf-winuser-setwindowrgn.md
- `nf-winuser-setwindowpos.md`, `nf-winuser-setforegroundwindow.md`, `nf-winuser-setfocus.md`, `nf-dwmapi-dwmenableblurbehindwindow.md`,
  `ne-shellapi-query_user_notification_state.md` in the same repository
- https://raw.githubusercontent.com/MicrosoftDocs/win32/docs/desktop-src/inputdev/wm-nchittest.md, and in the same repository
  `winmsg/wm-nccalcsize.md`, `winmsg/extended-window-styles.md`, `winmsg/window-features.md`, `shell/taskbar.md`,
  `hidpi/wm-dpichanged.md`, `direct3ddxgi/for-best-performance--use-dxgi-flip-model.md`
- https://raw.githubusercontent.com/MicrosoftDocs/windows-dev-docs/docs/hub/apps/develop/composition/spring-animations.md
- https://github.com/microsoft/microsoft-ui-xaml/blob/main/dxaml/xcp/dxaml/lib/DesktopWindowImpl.cpp (main branch, which may differ from 2.7.2)
- https://github.com/dotMorten/WinUIEx/blob/main/src/WinUIEx/TransparentTintBackdrop.cs
- https://github.com/microsoft/microsoft-ui-xaml/issues/7690, seen only through a search summary
