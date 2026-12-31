# Performance

What ISLAND costs, measured on Windows, with the targets it misses. Every number comes from a named run. Nothing is estimated.

## Targets

| Target | Measured (x64 / ARM64) | Result |
|---|---|---|
| Idle CPU below 1 % | 0 % / 0.01 % of the PC at rest | **Met** |
| Idle memory below 150 MB working set | 114 / 126 MB before any panel was opened | **Met** |
| The same after use | 193 / 218 MB one minute after every panel was used once | **Missed** |
| Warm response below 50 ms | Shortcuts: median 22 to 28 ms, slowest 34 ms (x64) | **Met** |
| | Click on the island: median 43 ms, 1 of 8 above 50 ms (x64) | **Missed** now and then |
| | Pointing at the island: median 112 ms | **Missed on purpose**: it waits 90 ms, so that passing over it does nothing |
| Cold start below 2 s | 1.2, 1.9 and 4.1 s / 0.7, 0.8 and 1.1 s | **Missed** on x64, see below |
| Frame time below 16.67 ms at 60 Hz | Median 15.8 ms, but for Home and the launcher one frame in twenty takes 31 ms or longer (x64) | **Missed**, without a graphics card |
| Frame time below 8.33 ms at 120 Hz | | **Not measured**: no such screen |

## What was measured

- **Run:** [52897604814](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52897604814), 2026-12-31, the builds called `base`. That is
  commit `5496ae3` without `46690e0` and `8781687`, two changes that were tried and rejected, see below. The measured commit `5f037f2` adds
  only the workflow and a helper that counts garbage collections in a session of its own. The raw files are kept in the branch
  [`ci-evidence/performance`](https://github.com/Rsign1279/Windows-Dynamic-Island/tree/ci-evidence/performance).
- **Since then** the handling of focus and small parts of the settings and usage panels changed. That was not measured again.
- **Machines:** GitHub's hosted runners, virtual, with 4 logical processors, 16 GB, a 1024x768 screen at 64 Hz on "Microsoft Hyper-V Video", and
  **no graphics card**: Windows draws with the processor. The processor differs from job to job.

| | x64 | ARM64 |
|---|---|---|
| Windows | Server 2025 Datacenter, 10.0.26100 | 11 Enterprise, 10.0.26200 |
| Processor | AMD EPYC 7763; start: EPYC 9V74 | Cobalt 100; memory: Cobalt 200 |

Every scenario starts the published app with empty data and normal user rights, and drives it with real mouse and keyboard input. It fails if the
app logged an unhandled error. The memory scenario also fails if the app stops drawing. The code is in
[Performance.cs](tests/Island.E2E/Performance.cs).

## Memory

One session per column, in MB.

| | x64 working set | x64 private bytes | ARM64 working set | ARM64 private bytes |
|---|---|---|---|---|
| 5 s after the start | 115 | 30 | 126 | 31 |
| 45 s later, at rest | 114 | 30 | 126 | 31 |
| After every panel, all settings pages and music | 206 | 92 | 223 | 89 |
| One minute later | 193 | 91 | 218 | 85 |
| After opening 60 panels quickly | 177 | 96 | 231 | 96 |

At rest the app has 25 (x64) or 26 (ARM64) threads and about 860 handles; one minute after every panel 27 or 28 threads and about 1200 to 1270 handles.

**What it consists of**, after every panel, x64:

| | MB |
|---|---|
| Program files such as WinUI, .NET and Windows itself, shared with other programs | 101 |
| Other shared memory | 34 |
| Private memory outside the .NET heap | 59 |
| .NET heap | 7 |
| Private parts of program files | 5 |

Two thirds are shared pages, and .NET objects hardly matter. What the private 59 MB belong to was not found out.

**Not explained:** the full end-to-end run, which also uses UI Automation, Edge and many more activities, ends higher, and private bytes on x64 vary a lot:
246 MB working set and 232 MB private at `b8703d3` ([run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52889214471)), 241 and 110 MB at
`326fd7b` ([run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52891352685)). ARM64: 252 and 105 MB, 177 and 101 MB.

## CPU

Share of the whole PC (4 logical processors). At rest over 30 s, music playing and paused over 30 s, open panels over 20 s.

| | x64 | ARM64 | Thread switches per second, x64 / ARM64 |
|---|---|---|---|
| Nothing to show | 0 % | 0.01 % | 0.03 / 0.7 |
| Home open | 0 % | 0 % | 1.2 / 1.4 |
| Music paused | 0 % | 0 % | 0.2 / 0.5 |
| Music playing, small | 0.12 % | **1.56 %** | 62 / 326 |
| Player open | **1.11 %** | **1.87 %** | 352 / 353 |

Windows' own compositor (`dwm.exe`) works for the animation as well and is not in the table: 0 / 1.1 % of the PC more with the small animation, and
0.8 / 1.4 % with the open player.

At rest ISLAND does practically nothing. While music plays its animation keeps running, and here the processor has to draw it. What it costs with a
graphics card is unknown.

## Response

From the injected input to the first change that Windows presents on the island, read from desktop duplication. The screen refreshes every 15.6 ms, so
single values are that coarse. "Again" is 8 samples from 2 sessions, "first" is the first time in each of the 2 sessions.

| ms | x64 first | x64 again: median, slowest | ARM64 first | ARM64 again: median, slowest |
|---|---|---|---|---|
| Shortcut, Home | 21, 27 | 27, 34 | 18, 18 | 18, 33 |
| Shortcut, clipboard | 37, 48 | 22, 33 | 65, 66 | 34, 34 |
| Shortcut, launcher | 21, 34 | 28, 34 | 33, 34 | 18, 34 |
| Click on the island | 49, 75 | 43, 53 | 50, 65 | 33, 50 |
| Pointing at the island | 144, 154 | 112, 128 | 129, 129 | 113, 113 |

- The ARM64 values are from the build **with** the two rejected changes. In the session of the other build, Escape did not close a panel twice, and the scenario
  stopped. It kept drawing; the cause was not known when this was written.
- Opening the settings is missing: the test's own pauses were in the number. The scenario is corrected but has not run since.

## Frames

Time between presented changes while a panel opens by shortcut, 8 times each (x64):

| | Intervals | Median | 95 % are below | Longest |
|---|---|---|---|---|
| Home | 149 | 15.8 ms | 31.1 ms | 62.5 ms |
| Clipboard | 162 | 15.8 ms | 16.5 ms | 31.7 ms |
| Launcher | 155 | 15.8 ms | 31.2 ms | 46.8 ms |

One refresh is 15.6 ms. Most frames arrive on time, some take two refreshes, a few up to four. Whether a PC with a graphics card does better was not tested.

## Start

From starting the process to the visible window.

| | x64 | ARM64 |
|---|---|---|
| Warm, 6 starts: median, slowest | 253, 474 ms | 269, 327 ms |
| Cold, 3 starts | 1171, 1941, 4079 ms | 712, 805, 1138 ms |

"Cold" means that Windows' file cache was emptied first. It is not a restart of the PC. The values scatter widely: on the same x64
machine, minutes later, the build with the rejected changes took 0.9, 16.4 and 33.9 s, while an older build (`804a300`) took 0.7 to 1.5 s in six starts in
[another run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52893485398). Whether that is the build or the machine's disk is not known. Treat the cold start on x64 as **not under control**, not as "about 2 s".

## Hooks of coding agents

What a hook adds to each step of a coding agent, including the start of `island-hook.exe`. One sample per run, from the full end-to-end runs. The goal in
[ADR 0003](docs/adr/0003-agent-ipc.md) is below 50 ms: **met**.

| Run | ISLAND open, x64 / ARM64 | ISLAND closed, x64 / ARM64 |
|---|---|---|
| [`5845e45`](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52704849520) | 11 / 22 ms | 13 / 23 ms |
| [`b8703d3`](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52889214471) | 22 / 19 ms | 16 / 12 ms |
| [`326fd7b`](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52891352685) | 15 / 35 ms | 12 / 25 ms |

## Tried and rejected

Both were compared in the run above against the same source without them.

- **A limit of 4 MB on garbage before .NET collects** (`46690e0`): no effect. The app allocates only about 16 to 20 MB in the 4.5 minutes of the memory
  scenario. The runtime's own limit was 16 MB on x64 and 6 MB on ARM64.
- **Releasing closed panels and collecting after 30 s** (`8781687`): private bytes at the end of the scenario were 8 to 17 MB lower in all 4 comparisons. The working
  set one minute after use was 183 instead of 193 MB on x64 and 213 instead of 218 MB on ARM64, still far above 150 MB; in a second pair it was higher on
  x64 and the same on ARM64. Removing views and then forcing a collection is also what had set off a freeze in WinUI, since fixed. Not worth that for
  about 10 MB.

| Collections in the memory scenario (generation 0 / 1 / 2) | x64 | ARM64 |
|---|---|---|
| Without both | 7 / 7 / 7 | 14 / 11 / 11 |
| With both | 9 / 9 / 9 | 16 / 13 / 13 |

Emptying the working set would make the number look good without freeing anything, so ISLAND does not do it.

## Not measured

- A real graphics card, its load and memory; 120 Hz and faster screens; scaling above 100 %; several monitors
- Battery use and energy saver
- The visualizer with real sound: the machines have no audio device
- Hours of use; the longest session here took less than 5 minutes
- The first start after a restart of the PC

## Measure it on your PC

Task Manager, *Details*, shows CPU and memory of `Island.exe`; add the columns *Working set* and *Commit size* (private bytes).

For everything above, on Windows, from the repository:

```powershell
build/publish.ps1 -Platform x64      # or ARM64
tests/e2e/run.ps1 -AppDir artifacts/publish/x64 -OutDir perf -Only 'Performance'
```

Quit ISLAND first. For about a quarter of an hour this moves the mouse, types, and replaces what is in the clipboard. The start scenario needs an administrator, because it
empties the file cache of the whole PC. Results are in `perf/results.md`, `perf/measurements.txt` and `perf/performance-*.txt`.
