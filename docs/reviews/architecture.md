# Architecture review

## Proposed solution

Keep C#, .NET 10 and WinUI 3, code-only (ADR 0001). Keep the single transparent window with `SetWindowRgn`, corrected in
three places (ADR 0002). Keep the named pipe and hook, but replace `CurrentUserOnly` with an explicit ACL (ADR 0003).

## Did the decision survive?

Yes, but narrowly. On the nine requested criteria WinUI 3 ties with WPF and scores below both options without XAML. It is
chosen because its springs run off the UI thread and it brings text input and accessibility. With equal weights on all ten
criteria WPF is one point ahead. ADR 0001 lists exit criteria and two fallbacks.

## Feasibility

Shown on Windows Server 2025 x64 only. The windows-11-arm run showed the Windows setup page in every screenshot, so it is
evidence of building and starting, not of the overlay.

## Findings from the spike's own evidence

1. A white 3 px line above the expanded island, and all content shifted by (3, 3): a leftover window frame.
2. The region cut the right and bottom edges of the compact pill (47 px high instead of 48, jagged corners).
3. The region covers start and end but not spring overshoot. This one is calculated, not seen.
4. The spike never clicked, typed, dragged, changed DPI or measured idle cost or frame times.

## Alternatives rejected

WPF (UI-thread animation), Tauri and Electron (cursor polling for click-through, larger idle cost), C++ DirectComposition and
C# on Windows.UI.Composition (text input, lists and accessibility by hand). None was prototyped.

## Failure modes

The full list with mitigations is in ADR 0002. The worst are a click stealing focus, search boxes that cannot be typed in, and
a region that clips the pill during a morph.

## Performance

- Measured once: 102 MB (x64) and 104 MB (ARM64) working set; 125 and 138 ms from `OnLaunched` to shown.
- Referencing only the WinUI package drops about 21 MB of unused native files. Type-checked here, not run on Windows.
- Not measured: process start to first pixel, private bytes, idle CPU and GPU, frame times, hook latency.

## Security

- `CurrentUserOnly` compares the token owner. That breaks hooks from elevated terminals and can admit all administrators.
- .NET pipes do not reject remote clients, so the ACL must deny NETWORK.
- Other programs of the same user are not kept out, and the UI must not suggest that they are.

## How validated

- Read the pixels of the spike screenshots with a script and compared them with the coordinates in the spike source.
- Read the .NET 10 pipe source and WinUI's `DesktopWindowImpl.cpp` (main branch).
- Compiled the spike source on Linux against `Microsoft.WindowsAppSDK.WinUI` 2.7.2 alone: no errors or warnings.
- Nothing in this review was run on Windows by this agent.

## Remaining uncertainties

- Whether `SWP_FRAMECHANGED` and `WM_NCCALCSIZE` remove the frame. The cause is inferred.
- Whether a press on a WinUI control activates a `WS_EX_NOACTIVATE` window.
- Whether a restarted spring keeps its velocity, and what `Period` means exactly.
- Whether the smaller package reference runs, whether native AOT works here, and how tool windows behave on virtual desktops.
- learn.microsoft.com and issue pages were unreachable. The docs were read from their GitHub sources; items marked "seen only
  through a search summary" were not read directly.

## Sources

Listed in each ADR.
