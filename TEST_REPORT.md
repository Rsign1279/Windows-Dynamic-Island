# Test report

What was tested, how, and what was not. Every result here comes from a run of the named commit; nothing is estimated.

## Where the tests run

| Level | What it is | Runs on |
|---|---|---|
| Core tests | <!--core-->760<!--/core--> tests of all decisions: priorities, parsing, storage, approvals, timing | Linux, Windows x64, Windows ARM64 |
| Windows tests | <!--win-->73<!--/win--> tests against real Windows services: media sessions, clipboard, DPAPI, Credential Manager, pipes, shell | Windows x64, Windows ARM64 |
| End-to-end | <!--e2e-->43<!--/e2e--> scenarios with the published app on a real desktop: mouse, keyboard, drag and drop, UI Automation, screenshots | Windows x64, Windows ARM64 |
| Installer | Silent install, start, upgrade, uninstall, kept user data | Windows x64, Windows ARM64 |
| Security | CodeQL (C# and workflows), audit of dependencies for known vulnerabilities | Every push |

The machines are GitHub's hosted runners: `windows-2025` (Windows Server 2025, x64) and `windows-11-arm` (Windows 11, ARM64). Both are virtual,
with one 1024x768 screen at 100 % and 64 Hz, no graphics card, no sound device and no battery.

<!--runs-->Results are for commit [`0374566`](https://github.com/Rsign1279/Windows-Dynamic-Island/commit/037456601d8943c9cb72749cb06691f66b012b46): [end-to-end run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52912428148), [build, tests and installer](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52912429207).<!--/runs-->

## End-to-end scenarios

<!--table-->
| Scenario | x64 | ARM64 |
|---|---|---|
| Launch | pass (0.6 s) | pass (0.9 s) |
| Dormant pill is small, centered and passive | pass (0.9 s) | pass (1.6 s) |
| Hover and home | pass (7.1 s) | pass (8.1 s) |
| Settings | pass (3.2 s) | pass (4.9 s) |
| Switches work with mouse and keyboard, and their page can be left at any moment | pass (15.3 s) | pass (16.3 s) |
| Music from Microsoft Edge | pass (9.0 s) | pass (9.1 s) |
| The island rests when the music app is gone | pass (0.5 s) | pass (0.5 s) |
| Music appears without taking focus | pass (2.3 s) | pass (2.2 s) |
| Music hover, expand and metadata | pass (4.3 s) | pass (4.7 s) |
| Music buttons control the real session | pass (5.2 s) | pass (5.5 s) |
| Rapid skipping ends on the right track | pass (9.5 s) | pass (9.7 s) |
| Clicking elsewhere closes the panel | pass (2.3 s) | pass (2.4 s) |
| A program that takes the front for a moment does not close the panel | pass (6.6 s) | pass (7.5 s) |
| Agent activity is shown beside music | pass (0.9 s) | pass (1.0 s) |
| Approval: review, then allow | pass (6.1 s) | pass (7.1 s) |
| Approval: deny | pass (5.3 s) | pass (5.6 s) |
| Approval while a panel is open: a pill, not an interruption | pass (9.6 s) | pass (11.7 s) |
| Agent list | pass (2.2 s) | pass (3.1 s) |
| Completion returns to music by itself | pass (5.7 s) | pass (5.7 s) |
| Claude Code: connect in the settings | pass (9.5 s) | pass (10.2 s) |
| Claude Code: allow a real request | pass (5.9 s) | pass (9.6 s) |
| Claude Code: deny a real request | pass (5.8 s) | pass (6.3 s) |
| Claude Code: disconnect | pass (8.2 s) | pass (9.4 s) |
| Usage dashboard | pass (5.9 s) | pass (7.0 s) |
| Clipboard history | pass (5.2 s) | pass (5.5 s) |
| A panel that is reopened at once starts afresh | pass (3.1 s) | pass (3.2 s) |
| No invisible area stays after closing | pass (19.6 s) | pass (19.8 s) |
| Secrets are not recorded | pass (2.7 s) | pass (3.6 s) |
| Launcher finds and starts an app | pass (6.5 s) | pass (7.3 s) |
| Files dragged from File Explorer stay on the shelf | pass (13.3 s) | pass (13.2 s) |
| Hides behind a fullscreen window and returns | pass (0.8 s) | pass (0.8 s) |
| Works while the Start menu is open | pass (6.8 s) | pass (7.3 s) |
| Starting it again opens it, ready to type | pass (4.5 s) | pass (5.5 s) |
| High contrast gives the island an outline at once | pass (15.2 s) | pass (15.5 s) |
| Follows Windows' animation setting while running | pass (9.2 s) | pass (9.5 s) |
| Survives an Explorer restart | pass (4.0 s) | pass (4.1 s) |
| Idle resource use | pass (24.3 s) | pass (24.3 s) |
| Panels opened 40 times do not leak | pass (28.6 s) | pass (28.9 s) |
| Quits cleanly and starts again with a damaged settings file | pass (2.4 s) | pass (2.2 s) |
| A restart replaces the running instance | pass (2.7 s) | pass (2.6 s) |
| Started behind a fullscreen window, it stays out of the way | pass (3.1 s) | pass (3.0 s) |
| The relay lets agents continue when Island is closed | pass (0.2 s) | pass (0.1 s) |
| No unhandled error in the whole run | pass (2.4 s) | pass (2.4 s) |
<!--/table-->

The scenarios are in [tests/Island.E2E/Program.cs](tests/Island.E2E/Program.cs). Screenshots, recordings, logs and measurements of the latest run are on
the branches [`ci-evidence/windows-2025`](https://github.com/Rsign1279/Windows-Dynamic-Island/tree/ci-evidence/windows-2025) and
[`ci-evidence/windows-11-arm`](https://github.com/Rsign1279/Windows-Dynamic-Island/tree/ci-evidence/windows-11-arm).

## Integrations: what really ran

| Integration | Tested with | Not tested |
|---|---|---|
| Music | **Microsoft Edge** playing a page with a real media session, and our own test player that publishes one | Spotify, Apple Music, Media Player, YouTube in a browser with a real account |
| Claude Code | **The real CLI 2.1.358** on Windows, connected in ISLAND's settings, asking for a real permission. The language model behind it was a script | A session with a real account and model; versions other than this one |
| Codex, Gemini CLI | Messages in their documented hook format, sent through the real `island-hook.exe` | The real tools on Windows |
| Usage: Claude Code, Codex, Gemini CLI | Files and status line messages in their recorded format | Real accounts |
| Usage: GitHub Copilot, OpenRouter | Recorded and damaged answers | Requests with a real key |
| File shelf | **File Explorer**, dragging a real file | Other programs as the source |
| Launcher | The apps installed on the machines (about 175); Character Map was started | |

## Adversarial cases

| Case | Result |
|---|---|
| Rapid track changes | The last track wins, in 30 changes 60 ms apart. Found and fixed: a gap between tracks showed as an empty title |
| Missing, late or unreadable artwork | A neutral tile, then the picture. Found and fixed: a picture that failed to load once was never asked for again. Not fixable here: after fast skipping on a busy computer Windows itself lost the picture in 8 of 982 tries, for every program that asks ([run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52903674672)). The neutral tile then stays until the next track |
| The music app closes or crashes, session changes | The island rests within seconds |
| Media, agents and approvals at once; many agents | The most important one is shown, the others beside it |
| Agent crashes, closed pipe, ISLAND closed or quitting with an open request | The agent shows its own prompt. Nothing is ever approved |
| Oversized, malformed, repeated or hostile hook messages | Refused; the agent asks for itself |
| Expired key, rate limit, network loss, damaged answers | Shown as what they are; the last reading is marked stale |
| Many, huge, locked or secret clipboard contents | Limited or skipped. Secret detection is a heuristic |
| Large, missing, duplicate or network files on the shelf | Limited; the message says what was not added |
| Fullscreen window, before and after start | ISLAND hides and returns. Found and fixed: fullscreen windows were missed |
| Focus: typing in another app, Start menu open, second start | Passive updates never take the keyboard. Found and fixed: panels stayed open when Windows refused them the keyboard, and closed when a background program took the front for a moment |
| Explorer restart | Tray icon and position come back |
| Damaged, locked, read-only settings or database | ISLAND starts, keeps a backup and says so |
| Clock set back | Nothing freezes. Found and fixed in four services |
| Windows' animation setting, high contrast | Followed while running. Found and fixed: a change of the animation setting was only noticed at the next start |
| Energy saver | A unit test only; no machine here has a battery |
| Panels opened 40 times, 1000 shadows | No growth that lasts |
| A panel reopened while it still fades out | Found and fixed: it kept the last search instead of starting afresh |
| Garbage collection while a panel closes | Found and fixed: the island could stop drawing for good, see [docs/reviews/qa.md](docs/reviews/qa.md#the-freeze) |
| WinUI stops drawing | ISLAND notices after an unexpected error and replaces itself, at most once a minute |

What each finding was, and the regression test for it, is in [docs/reviews/qa.md](docs/reviews/qa.md) and
[docs/reviews/security.md](docs/reviews/security.md).

## Seen and not explained

- **Escape did not close a panel.** In one ARM64 session of the [performance run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52897604814),
  Home and then the launcher stayed open. The app kept drawing and logged nothing. A probe then opened a panel and pressed Escape 1056 times in 176 fresh
  starts, half of them on ARM64, [without a single failure](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52900233802). So the cause is
  not known, and it may still happen.

- **An invisible area stayed after a panel closed.** Once, on ARM64, clicks where the panel had been would have gone to ISLAND for at least 5
  seconds. 691 more openings did not repeat it. ISLAND now checks its mouse area a second way and corrects it, but the cause is not known. See
  [docs/reviews/qa.md](docs/reviews/qa.md#the-area-that-stayed).

## Not tested

These could not be done on the machines available. They are the first things to check on a real PC.

- Sleep and resume, locking the PC, hours of idling
- Two monitors, scaling other than 100 %, moving between scalings, unplugging a monitor
- 120 Hz and faster screens, a real graphics card, battery use
- Games in exclusive fullscreen; only a borderless fullscreen window was tested
- The audio visualizer with real sound. Its calculations are unit-tested
- Screen readers. Names and roles are checked through UI Automation, but nobody has listened to them
- Touch and pen
- A standard Windows account without administrator rights, managed PCs, non-English Windows
