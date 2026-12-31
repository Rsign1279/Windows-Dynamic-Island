# ADR 0001: Desktop framework

Status: accepted, with exit criteria · 2026-12-30

## Decision

C# on .NET 10 with WinUI 3 (Windows App SDK 2.7.2), code-only, unpackaged and self-contained. All motion runs on
`Microsoft.UI.Composition`. Win32 handles windowing. Domain logic stays in `Island.Core`, which has no Windows types, so
the UI layer can be replaced without rewriting the product.

## Evidence and its limits

The spike (`spike/overlay-feasibility`) ran on two GitHub runners. Its screenshots and logs are on the
`ci-evidence/spike-*` branches.

| Claim | windows-2025 x64 (Server 2025, build 26100) | windows-11-arm (build 26200) |
|---|---|---|
| Builds and stays running for 12 s | Measured | Measured |
| Working set at about 12 s | 102 MB, one sample | 104 MB, one sample |
| `OnLaunched` to window shown | 125 ms | 138 ms |
| Transparent window, spring morph, content clipped by the pill | Seen in screenshots | **Not shown** |
| `WindowFromPoint` outside the region is not our window | Measured | **Not shown** (it was also not our window inside) |
| Does not take the foreground when shown | Measured | Not meaningful |

- The ARM run proves only that the program builds and starts. The Windows privacy setup page covered the desktop in all
  12 screenshots, which are byte-identical.
- The x64 run is Windows Server, not a Windows 11 client.
- Not measured anywhere: process start to first pixel, private bytes, idle CPU and GPU, frame times, flicker, clicks,
  keyboard focus, drag and drop, any DPI other than 100%, more than one monitor.

## Scores

1 is poor, 5 is excellent. **M** measured by us, **D** documented by the vendor or read in source, **J** judgment. No
alternative was prototyped, so no other framework has an M score.

| Criterion (weight) | WinUI 3 | WPF | Tauri 2 | C++ DirectComposition | Electron | C# on Windows.UI.Composition |
|---|---|---|---|---|---|---|
| Animation quality (3) | 4 M/D | 2 J | 3 J | 4 J | 3 J | 4 D |
| Transparent rendering (3) | 3 M | 4 D | 3 J | 5 D | 3 D | 5 D |
| Windows API access (2) | 5 D | 4 J | 4 J | 5 D | 2 J | 5 D |
| Idle resources (2) | 3 M (memory only) | 3 J | 2 J | 5 J | 1 J | 4 J |
| Startup (1) | 3 M (partial) | 3 J | 3 J | 5 J | 2 J | 4 J |
| Drag and drop (2) | 4 D | 5 J | 3 J | 3 J | 3 J | 3 J |
| Maintainability (2) | 3 J | 4 J | 3 J | 1 J | 4 J | 2 J |
| Packaging (1) | 3 D | 4 J | 4 J | 5 J | 3 J | 4 J |
| AI integration extensibility (1) | 4 J | 4 J | 4 J | 2 J | 5 J | 4 J |
| **Weighted total, 9 criteria (max 85)** | **61** | **61** | **53** | **67** | **48** | **67** |
| Text input with IME, UI Automation, lists (3), added here | 5 D | 5 D | 5 J | 1 J | 5 J | 1 J |
| **Weighted total, 10 criteria (max 100)** | **76** | **76** | **68** | **70** | **63** | **70** |

## Reading the table honestly

- **On the nine requested criteria, WinUI 3 does not win.** The two options without XAML do. They lose once the product's
  text boxes, settings, lists and screen-reader support are counted, because each would have to be built by hand. That
  tenth criterion was added for this decision and it changes the result, so it is shown separately.
- **WPF ties, and wins by one point if all criteria weigh the same (38 to 37).** WinUI 3 is chosen because motion is the
  product. Composition springs keep running while the UI thread is busy. WPF advances its animation clocks on the UI
  thread and has no spring, and its per-pixel transparency goes through a layered window. If motion mattered less, WPF
  would be the better choice: it has supported transparency, per-pixel hit testing and older, better-understood drag and
  drop.
- Tauri and Electron need the mouse position polled to make a transparent window selectively click-through. A window that
  ignores the cursor also receives no drag-enter, which breaks dropping files on the pill.

## Consequences

Good
- One language from the services to the UI; WinRT media, clipboard and notification APIs are called directly.
- Controls bring IME, UI Automation, focus and high contrast with them.

Bad, and accepted
- **Building WinUI 3 without XAML files is outside the supported path.** `App` must implement `IXamlMetadataProvider` by
  forwarding to `XamlControlsXamlMetaDataProvider`, and merge `XamlControlsResources` in `OnLaunched`.
- **Transparency is a workaround** (ADR 0002), not a platform feature.
- **The compositor runs in our process.** The SDK ships its own `dwmcorei.dll` and `dcompi.dll`, so its render cost is
  charged to `Island.exe`. An endless animation on a settled island is a constant cost.
- About 100 MB working set before any feature exists.

## Rules that follow

1. **Reference `Microsoft.WindowsAppSDK.WinUI`, not the `Microsoft.WindowsAppSDK` metapackage.** The metapackage's win-x64
   payload is 76 MB uncompressed. AI, Search and Widgets are 18 MB of it and DWriteCore another 3 MB; ISLAND uses none of
   them. The spike source type-checks against the smaller reference. That it runs still has to be confirmed on Windows.
   `tools/typecheck.sh` then needs `-p:WindowsAppSDKSelfContained=false -p:MicrosoftWindowsAppSDKPackageDir=typecheck
   -p:WindowsAppSdkBootstrapInitialize=false`, because the package turns self-contained mode on by default.
2. Never resize the HWND to animate. WinUI has a confirmed leak in this area: `LinearGradientBrush` with absolute mapping
   keeps memory for each size the element has had (issue 13344). The fix was merged on 2026-12-22 and is not known to be in
   a release. Do not use that brush on an element that changes size.
3. Release builds use ReadyToRun, untrimmed. Windows App SDK supports native AOT from 1.6, but try it only as a separate CI
   experiment after a baseline exists. Keep it possible: make every class that derives from or implements a WinRT type
   `partial`, use source-generated JSON, avoid `{Binding}`, and do not pass collection expressions to WinRT APIs.
4. Create the settings, clipboard and launcher views on first use.
5. A control whose WinUI template animates to theme resources at rest gets its own template. The garbage collector can take such a
   value away while the control leaves the tree, and WinUI then stops drawing ([details](../reviews/qa.md#the-freeze)).

## Exit criteria

Revisit this decision if any of these hold after the mitigations in ADR 0002:
- the white frame, click-to-focus or flicker tests cannot be made to pass;
- the idle process uses more than 0.5% of one CPU core over 60 s, or its private bytes grow over a one-hour soak;
- a cold start to a visible pill takes more than 2 s on a typical laptop.

First fallback: keep XAML but host it with `DesktopWindowXamlSource` in our own `WS_POPUP` window created with
`WS_EX_NOREDIRECTIONBITMAP`. This removes the GDI surface behind most of the workarounds and keeps every view. It has not
been tried. Second fallback: draw the pill with `Windows.UI.Composition` and use XAML only for expanded panels.

## Sources

- Spike source and `ci-evidence/spike-windows-2025`, `ci-evidence/spike-windows-11-arm`
- NuGet payloads of `Microsoft.WindowsAppSDK.*` 2.7.2
- https://raw.githubusercontent.com/MicrosoftDocs/windows-dev-docs/docs/hub/apps/develop/composition/spring-animations.md
- https://raw.githubusercontent.com/MicrosoftDocs/windows-dev-docs/docs/hub/apps/windows-app-sdk/release-notes/windows-app-sdk-1-6.md (AOT)
- https://raw.githubusercontent.com/microsoft/CsWinRT/master/docs/aot-trimming.md
- https://github.com/microsoft/microsoft-ui-xaml/issues/13344, seen only through a search summary
- https://github.com/sotanakamura/winui3-without-xaml, seen only through a search summary (states that XAML-free apps are unsupported)
- https://www.electronjs.org/docs/latest/tutorial/custom-window-interactions, seen only through a search summary
- https://dev.to/manasightgg/why-i-chose-tauri-v2-for-a-desktop-overlay-in-2026-597h, seen only through a search summary
