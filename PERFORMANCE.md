# Performance

What ISLAND costs, measured on Windows, with the targets it misses. Every number comes from a named run. Nothing is estimated.

## Targets

| Target | Measured (x64 / ARM64) | Result |
|---|---|---|
| Idle CPU below 1 % | 0 % / 0 % of the PC at rest | **Met** |
| Idle memory below 150 MB working set | 115 / 91 to 122 MB before any panel was opened | **Met** |
| The same after use | 190 / 144 MB one minute after every panel was used once; 218 MB on ARM64 in an earlier run | **Missed** |
| Warm response below 50 ms | Shortcuts: median 18 to 34 ms, slowest 34 ms | **Met** |
| | Click on the island: median 49 / 49 ms, slowest 49 ms | **Just met**; 1 of 8 took 53 ms in an earlier run |
| | Click on Settings: median 60 / 65 ms, slowest 66 ms | **Missed** |
| | Pointing at the island: median 112 / 113 ms | **Missed on purpose**: it waits 90 ms, so that passing over it does nothing |
| Cold start below 2 s | 0.9 to 1.0 s / 0.9 to 1.1 s, three starts each | **Met here, not reliably**: up to 4.1 s on x64 in an earlier run, see below |
| Frame time below 16.67 ms at 60 Hz | Median 15.9 / 16.0 ms, but at least one frame in twenty takes 31 ms or longer | **Missed**, without a graphics card |
| Frame time below 8.33 ms at 120 Hz | | **Not measured**: no such screen |

## What was measured

- **Run:** [52909128730](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52909128730), 2026-12-31, commit `198c4df`; `4e4b995` adds only the place where the results are stored. The raw
  files are kept in the branch [`ci-evidence/performance`](https://github.com/Rsign1279/Windows-Dynamic-Island/tree/ci-evidence/performance), folder `198c4df`.
- **Since then** ISLAND also notices when Windows' animation setting changes. That was not measured again.
- **Earlier numbers were partly wrong.** Animations are off on the x64 machine, and ISLAND follows that. So the frame times and the cost of music on x64 that stood
  here before came from an island that did not move. The tests now turn animations on. "An earlier run" below is
  [52897604814](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52897604814), and is quoted only where motion does not matter.
- **Machines:** GitHub's hosted runners, virtual, with 4 logical processors, 16 GB, a 1024x768 screen at 64 Hz on "Microsoft Hyper-V Video", and
  **no graphics card**: Windows draws with the processor.

| | x64 | ARM64 |
|---|---|---|
| Windows | Server 2025 Datacenter, 10.0.26100 | 11 Enterprise, 10.0.26200 |
| Processor | AMD EPYC 7763 | Cobalt 100 |

Every scenario starts the published app with empty data and normal user rights, and drives it with real mouse and keyboard input. It fails if the
app logged an unhandled error. The memory scenario also fails if the app stops drawing. The code is in
[Performance.cs](tests/Island.E2E/Performance.cs).

## Memory

One session per column, in MB.

| | x64 working set | x64 private bytes | ARM64 working set | ARM64 private bytes |
|---|---|---|---|---|
| 5 s after the start | 115 | 31 | 122 | 31 |
| 45 s later, at rest | 115 | 30 | 91 | 31 |
| After every panel, all settings pages and music | 208 | 94 | 201 | 88 |
| One minute later | 190 | 88 | 144 | 83 |
| After opening 60 panels quickly | 175 | 95 | 148 | 94 |

Private bytes are the steadier number. Windows takes pages from the working set whenever it likes, so that differs between runs: the ARM64 values were 126, 126, 223, 218
and 231 MB in the earlier run.

At rest the app has 24 or 25 threads and about 860 handles; one minute after every panel 27 threads and about 1210 to 1270 handles.

**What it consists of**, after every panel, x64:

| | MB |
|---|---|
| Program files such as WinUI, .NET and Windows itself, shared with other programs | 102 |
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
| Nothing to show | 0 % | 0 % | 0.03 / 0.2 |
| Home open | 0 % | 0 % | 0.7 / 0.5 |
| Music paused | 0 % | 0 % | 0.2 / 0.6 |
| Music playing, small | **1.0 %** | **1.2 %** | 332 / 284 |
| Player open | **1.25 %** | **1.1 %** | 357 / 299 |

Windows' own compositor (`dwm.exe`) works for the animation as well and is not in the table: 0.7 / 1.2 % of the PC with the small animation, and
0.9 / 0.8 % with the open player.

At rest ISLAND does practically nothing. While music plays its animation keeps running, and here the processor has to draw it. What it costs with a
graphics card is unknown.

## Response

From the injected input to the first change that Windows presents on the island, read from desktop duplication. The screen refreshes every 15.6 ms, so
single values are that coarse. "Again" is 8 samples from 2 sessions, "first" is the first time in each of the 2 sessions.

| ms | x64 first | x64 again: median, slowest | ARM64 first | ARM64 again: median, slowest |
|---|---|---|---|---|
| Shortcut, Home | 27, 33 | 20, 33 | 17, 33 | 18, 33 |
| Shortcut, clipboard | 49, 50 | 34, 34 | 66, 66 | 33, 34 |
| Shortcut, launcher | 44, 44 | 28, 34 | 33, 34 | 18, 33 |
| Click on the island | 49, 81 | 49, 49 | 49, 65 | 49, 49 |
| Click on Settings in Home | 43, 66 | 60, 66 | 49, 66 | 65, 66 |
| Pointing at the island | 122, 128 | 112, 138 | 113, 128 | 113, 113 |

## Frames

Time between presented changes in all transitions of the response scenario: opening and closing panels by shortcut and mouse, and pointing at the island.

| | Intervals | Median | 95 % are below | Longest |
|---|---|---|---|---|
| x64 | 3216 | 15.9 ms | 31.6 ms | 64.1 ms |
| ARM64 | 3141 | 16.0 ms | 31.8 ms | 78.0 ms |

One refresh is 15.6 ms. Most frames arrive on time, more than one in twenty takes two refreshes, a few up to five. No kind of transition is clearly better than
the others: 95 % are below 30 to 47 ms everywhere. Whether a PC with a graphics card does better was not tested.

## Start

From starting the process to the visible window.

| | x64 | ARM64 |
|---|---|---|
| Warm, 6 starts: median, slowest | 269, 285 ms | 286, 346 ms |
| Cold, 3 starts | 886, 989, 1015 ms | 854, 914, 1054 ms |

"Cold" means that Windows' file cache was emptied first. It is not a restart of the PC. On x64 the cold start is **not reliably below 2 s**: the
[earlier run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52897604814) took 1.2, 1.9 and 4.1 s, and a build with two small changes that were later dropped took up to 33.9 s on the same machine, minutes later. Whether
that was the machine's disk is not known.

## Hooks of coding agents

What a hook adds to each step of a coding agent, including the start of `island-hook.exe`. One sample per run, from the full end-to-end runs. The goal in
[ADR 0003](docs/adr/0003-agent-ipc.md) is below 50 ms: **met**.

| Run | ISLAND open, x64 / ARM64 | ISLAND closed, x64 / ARM64 |
|---|---|---|
| [`5845e45`](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52704849520) | 11 / 22 ms | 13 / 23 ms |
| [`b8703d3`](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52889214471) | 22 / 19 ms | 16 / 12 ms |
| [`326fd7b`](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52891352685) | 15 / 35 ms | 12 / 25 ms |

## Tried and rejected

Both were compared in the [earlier run](https://github.com/Rsign1279/Windows-Dynamic-Island/actions/runs/52897604814) against the same source without them.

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
