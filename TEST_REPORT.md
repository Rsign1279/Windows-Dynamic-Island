# Test report

What was tested, how, and what was not. Every result here comes from a run of the named commit; nothing is estimated.

## Where the tests run

| Level | What it is | Runs on |
|---|---|---|
| Core tests | <!--core--><!--/core--> tests of all decisions: priorities, parsing, storage, approvals, timing | Linux, Windows x64, Windows ARM64 |
| Windows tests | <!--win--><!--/win--> tests against real Windows services: media sessions, clipboard, DPAPI, Credential Manager, pipes, shell | Windows x64, Windows ARM64 |
| End-to-end | <!--e2e--><!--/e2e--> scenarios with the published app on a real desktop: mouse, keyboard, drag and drop, UI Automation, screenshots | Windows x64, Windows ARM64 |
| Installer | Silent install, start, upgrade, uninstall, kept user data | Windows x64, Windows ARM64 |
| Security | CodeQL (C# and workflows), audit of dependencies for known vulnerabilities | Every push |

The machines are GitHub's hosted runners: `windows-2025` (Windows Server 2025, x64) and `windows-11-arm` (Windows 11, ARM64). Both are virtual,
with one 1024x768 screen at 100 % and 64 Hz, no graphics card, no sound device and no battery.

<!--runs--><!--/runs-->

## End-to-end scenarios

<!--table--><!--/table-->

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
