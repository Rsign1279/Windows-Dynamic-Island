# Adversarial QA review

Everything below ran on Linux (756 Core tests) or was only compiled. **Nothing was run on Windows by this review.** Statements
about Windows behavior come from reading the code and from the evidence branches of runs 5845e45 and 76a343c.
"Failed first" means that the regression test was seen failing before the fix.

**Status since:** everything under "Changes needed" was applied afterwards, except two low items named there. The scenarios under
"E2E scenarios to add" that exist now, and what they showed on Windows, are in [TEST_REPORT.md](../../TEST_REPORT.md). The table of failures
below describes the runs named above, not the current state.

## What the Windows runs show

| Failure | Cause |
|---|---|
| Escape did not close Home (ARM, 5845e45) | **Product, S0.** The Start menu was open. Windows refused `SetForegroundWindow`, `IslandShell.UpdateFocus` ignores the result, so Escape went to Start. As ISLAND was never activated, clicking elsewhere does not close the panel either. |
| Island gone after Explorer restart (ARM, 5845e45) | **Not the product.** Windows' fullscreen privacy page was in front (screenshot, and `fullscreen=True` in the log); hiding was right. |
| Relay did not exit in 60 s (both, 76a343c) | **Test.** The run was filtered, so the scenario that quits ISLAND was skipped. ISLAND showed the approval (last log line) and the relay waited for the user. |
| "Agent activity beside music", "Agent list" (x64, 76a343c) | **Test.** Same filter: the player started just before, its session arrived after the agent, and at equal priority the newest is in front. |
| Fullscreen window not detected (both, 76a343c) | **Product**, found later with a trace: `GetForegroundWindow` can still return 0 while the foreground event is delivered. The watcher now uses the window that the event names. |
| File drop ignored (both, 76a343c) | **Product**, found later: XAML's `AllowDrop` never registered the overlay window as a drop target. It now registers its own OLE drop target. |

## The list

| Tried | Result | Defect: root cause and fix | Regression test |
|---|---|---|---|
| Rapid skips | Fixed | M1 medium: a failed metadata read blanked the title and was never repeated (0x80030070 in a CI log). Three retries, old title stays. | None; compiled only |
| Missing or late artwork | Fixed | M2 medium: a track without a picture kept the previous one's. Late artwork was already dropped by track key. | `TrackCoordinatorTests`, failed first |
| Session switch and loss, unsupported commands | Held | | Existing |
| Media and agents at once | Held | | `Media_agents_and_approvals_at_once_leave_nothing_behind` |
| Many agents | Fixed | A1 low: prompts of evicted sessions stayed forever. Now withdrawn. | `AgentServiceTests` |
| Agent crash, outdated news | Fixed | A2 medium: "failed" or "question" notices stayed after the agent went on. | `Only_the_latest_news_about_an_agent_is_shown`, failed first |
| Expired auth, 429, huge answers | Held | Limits come from the security review. | Existing |
| Malformed answers | Fixed | U1 medium: answers that are not an object, null windows, and overflowing numbers threw. | `HttpProvidersTests`, `ClaudeUsageProviderTests`, failed first |
| Stale usage, past resets, clock changes | Fixed | T1 **high**: with the clock set back, media, usage, agents and the app list froze, and the media worker could stop for good. Waits longer than possible now count as due. | In each service's tests, failed first; `MediaService` compiled only |
| Many, huge, locked clipboard changes | Held | | New in `ClipboardMonitorTests`; not run |
| Large, invalid, duplicate, deleted drops; network paths | Held | SH1 low: the first save could race the load. | `FileShellTests` (dead share, long path), not run; none for SH1 |
| Monitor removal, DPI | By reading | C4 below | `WindowTests`, not run. DPI change and removal: not testable here |
| Sleep and resume | By reading | C4 below | Not testable here or on a runner |
| Explorer restart | By reading | Icon and position are restored | Existing E2E |
| Fullscreen | Fixed later | See above, and C3, F1, F2 | `WindowTests`, E2E |
| Focus conflicts | Fixed later | S0, S3, S4 | E2E |
| Reduced motion, energy saver | Fixed | V1 low: the waveform ignored the change until reopened. | "Follows Windows' animation setting while running" for the setting; energy saver compiled only |
| Extended idle | Partly | M3 low: one token source leaked per track. | Hours of idling: not tested |
| Network loss | Fixed | U2 low: a connection lost while reading was reported as an error, not as offline. | `HttpProvidersTests` |
| Settings corrupt, locked, read-only, newer | Fixed | D1 **high**: a file locked at start gave defaults, and the next change overwrote the user's settings. D2 **high**: a duplicate key stopped the app from starting. D3 low: a backup on every start. | `SettingsStoreTests`, failed first; `ReadOnlyDataTests`, not run |
| Database corrupt, locked, read-only, newer | Held | | `A_locked_database_is_used_again_once_it_is_free`; `ReadOnlyDataTests`, not run |
| Shutdown with work in flight, use after dispose | Held in Core | S10 below | Existing |
| Two launches at once | Fixed | V2 low: the running instance could not take the keyboard. | `SingleInstanceTests`, not run |
| `async void`, UI-thread work | Fixed | V3 medium: clipboard delete, pin and clear used SQLite on the UI thread. V4 medium: any activity update erased a half-typed key in Usage. | None; compiled only |

`UsageModel.IsStale` (a contract file) now also calls a reading from the future stale.

## Changes needed in files outside this review

All applied, except the two marked *not applied*.

**High**
- **S0** `IslandShell.UpdateFocus`: check `GetForegroundWindow() == _window.Hwnd` after `SetForegroundWindow`. If not, close the panel on
  the next foreground change unless it is ours, a hold or a drag. Closing must not depend on having been active.
- **C2** `Composition.Start`: an exception halfway is marked handled and leaves a process with no tray and no quit listener that still
  holds the mutex. Call `instance.Listen` and create the tray first; on failure tear down and exit.
- **F1** `FullscreenWatcher.OnEvent`: has no try/catch, and an exception in an unmanaged callback ends the process.

**Medium**
- **C3** `FullscreenWatcher` constructor evaluates before `Changed` has a subscriber, so an app already fullscreen at start is never reported.
- **C4** Call `_fullscreen.Evaluate()` after every `Place()`; after resume also `SetTopmost` and refresh usage
  (the refresh is *not applied*: the next regular refresh does it, and old readings are marked as such).
- **C5, C6** Tell the user about hotkeys that `Apply` returns as taken, and about `SettingsStore.LastSaveFailed`.
- **C8** `--reset` exits without restarting ISLAND when quitting or deleting fails. Retry briefly, then always restart.
- **S1** `Render`: if `Activate` throws, the old view stays at the new size. In the catch, set `_view = null` and show nothing.
- **S2** `_satellites.Clicked` opens Notification as an empty panel that never expires; use the mapping in `OpenShown`. That mapping
  tests for `UsageSnapshot`, which notices never carry.
- **S3** Call `SetVisible(true)` before `UpdateFocus`; a hidden window cannot take the keyboard.
- **S4** `Hold.Dispose`: after the last hold, close the panel if another window is in front. Otherwise it stays open.
- **S5** `OnDrop`: complete the deferral before `await handler(paths)`; Explorer waits for it while network paths are probed.
- **F2** Clicking a window on another monitor counts as leaving fullscreen. Keep `_fullscreenWindow` while it still covers its monitor.

**Low**
- **C7** Say when dropped files were duplicates or the shelf is full. **C9** A second launch can close an open panel; it should open.
- **S6** Reset hover when hiding; no exit event arrives and notices then never expire.
- **S8** The shadow is painted twice per morph: 0.6 ms at 100 %, 2.5 ms at 200 % here. Cache it by size.
- **S10** `ApplyHover` needs a `_disposed` check. **S12** Audio capture goes on while the PC is locked. **S13** High contrast is read once.
- **F3** `IsFullscreen` lists all monitors on every move event; ask for the one. **H1** `Hotkeys._nextId` never restarts.
- `HostWindowFinder.Focus` lists processes on the UI thread (*not applied*: it runs only on a click, and Windows allows the change of
  focus only right after one). No defects found in `AgentsView`, `ApprovalView`, `HookPipe` or `IntegrationInstaller`.

## The freeze

Found on 2026-12-31 by an end-to-end run that failed only on x64, after the same scenarios had passed in earlier runs.

- **Seen:** from one moment on, every panel stayed empty. The app still answered shortcuts, hooks and `--quit`, but the log counted
  0 frames in every transition.
- **Cause:** `errors.log` had one entry, 0x800F1001. Its message is "Invalid attribute value Unknown for property Stroke". WinUI's
  template of `ToggleSwitch` animates `Stroke` to a theme resource even at rest. If the .NET garbage collector runs while a page with
  switches is being removed, that value is gone but the animation still runs. The exception ends WinUI's frame loop.
- **Proof:** a page with six switches, filled and cleared for 45 s. With WinUI's template and forced collections it froze in the first
  round on x64 and on ARM64. The same with our template: no error in 151 and 149 rounds. Hovered buttons: none in 152 and 147.
- **Fix:** our switches have a template with the colors written into it (`Controls/Toggle.cs`).
- **Safety net:** after any unexpected error in the UI, the app checks that frames still arrive, and otherwise restarts itself.
  Tried with a real freeze (WinUI's template put back, forced collections) on x64: the app replaced itself within a minute. On ARM64
  the freeze did not come in six attempts, so there the recovery is untested; the restart itself is tested on both.
- **Wider check:** the whole end-to-end run with a forced collection every 50 ms: no unexpected error on either machine.
- **Regression tests:** "Switches work with mouse and keyboard, and their page can be left at any moment", "A restart replaces the
  running instance" and "No unhandled error in the whole run".

## The panel that folded away

- **Seen:** on ARM64, a request under review closed while it was still pending, in two of five runs.
- **Cause, seen:** in a later run that logged which window closed a panel, OneDrive's window did so to the music panel while OneDrive was
  installing itself. A check of the front window every 15 ms never saw it, so it was there only for a moment. ISLAND closes panels when
  another program comes to the front, as flyouts do.
- **Cause, inferred:** the runs in which the request closed did not log the window, so that it was OneDrive there too is likely, not proven.
- **Fix:** a panel closes only if the front is still somewhere else 50 ms later.
- **Not covered:** the CI desktop now keeps OneDrive from starting, so the fix is tested with a stand-in and not with OneDrive itself.
- **Regression test:** "A program that takes the front for a moment does not close the panel".

## The area that stayed

- **Seen:** once, on ARM64 (run 52903689509). The clipboard panel closed and looked closed, but its window region kept the size of the
  panel for at least 5 seconds. An invisible area then takes the clicks meant for the program below.
- **Cause:** not found. A lost timer was the first idea; [90 tries](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52904777297)
  on each architecture lost none. [691 more openings](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52905354432) on ARM64 did not repeat it. The 545 on x64 say nothing about it, because
  animations are off there.
- **Change:** the region no longer depends on one timer. A second check, on another kind of timer, looks at how things are now, repeats
  while the island still moves, and asks Windows whether the region is in place. If not, it logs that and tries again. This covers both
  ways it could have happened that we know of, a lost timer and a refused region. It is a safeguard, not a proven fix.
- **Regression test:** "No invisible area stays after closing" closes a panel at 16 moments of its opening motion.

## The panel that remembered

- **Seen:** by the probe above. 137 of 545 openings on x64 did not show the full clipboard list.
- **Cause:** a panel is reset when it has faded out. Reopened before that, within about 0.2 seconds, it was never reset and still had the
  last search. By the code, the same went for a half-typed key in Usage and a request under review.
- **Fix:** a panel that is reopened while it fades out is reset first.
- **Regression test:** "A panel that is reopened at once starts afresh".

## Everything on x64 stood still

- **Seen:** the x64 machine runs Windows Server, where animations are off. ISLAND followed that, so until commit `198c4df` no x64 run tested
  or measured motion, and nobody had noticed.
- **Change:** the tests turn animations on and put the setting back at the end.
- **Found with it:** a running ISLAND did not notice when the setting changed. It relied on `UISettings.AnimationsEnabledChanged`, which did
  not fire once in [four changes](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52911948717) on each machine. Windows' message about changed settings came every time, within 5 ms, and ISLAND now uses that.
- **Regression test:** "Follows Windows' animation setting while running". Its first version was wrong: it changed the setting without saving it,
  and Windows announces only saved changes.

## E2E scenarios to add

1. Open Start, then Home by click: Escape closes it; so does a click elsewhere.
2. Start ISLAND while a fullscreen window is already there.
3. Hotkey while hidden behind a fullscreen window, then type.
4. Pause in the hover card does not open the panel (S7: `Tapped` may also fire for buttons).
5. Escape in Usage and in an empty shelf, which name no first focus (S11).
6. Launch ISLAND a second time, then type into the search.
7. Quit from the tray while an approval waits; the relay must return at once.
8. Type a key in Usage while an agent event arrives.

Make every scenario set up its own state (quit ISLAND, start the player and wait), so that filtered runs mean something.

## Flaky tests

Seen under heavy load only. Fixed, all three measured the computer and not the code: `Warns_once_per_threshold_and_window`,
`Dead_share_times_out_once_and_does_not_pile_up_probes`, `Deterministic_and_fast`. Not fixed, cause not proven, once each:
`Does_not_allocate_per_frame`, `Persists_only_when_enabled`.

Reading the code behind the last one showed a real gap, whether or not it is what failed: shelf paths stayed in the database if ISLAND ended
before it could delete them after saving was turned off. They are now deleted at the next start.
"Paths_left_behind_are_deleted_at_the_next_start_when_saving_is_off" failed before the change.
