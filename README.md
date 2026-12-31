<div align="center">
<img src="assets/island.png" width="96" alt="">

# ISLAND

**A small black island at the top of your Windows 11 screen, for music, coding agents, AI usage, files, clipboard and apps.**

[Download](https://github.com/Rsign1279/Windows-Dynamic-Island/releases/latest) · [What works](TEST_REPORT.md) · [Security](SECURITY.md) · [Changelog](CHANGELOG.md)

![The island expands from a small pill to the music player](docs/images/music-expand.gif)

</div>

ISLAND is a native desktop app (C#, WinUI 3, Windows Composition). It rests as a thin pill, grows when something is worth your
attention, and gets out of the way again. Nothing is sent anywhere unless you add a key for a usage service.

## What it does

| | |
|---|---|
| **Music** | Shows and controls whatever plays through Windows' own media controls: Spotify, browsers, Media Player and others. |
| **Coding agents** | Claude Code, Codex and Gemini CLI: what each session is doing, and when one needs you. |
| **Approvals** | Read the complete command, then allow it once or deny it. Works for Claude Code and Codex. ISLAND never approves by itself. |
| **AI usage** | The limits your tools report, such as the 5-hour and weekly windows. Never an invented percentage. |
| **File shelf** | Drag files up from Explorer, drag them out later. References only; the originals are not touched. |
| **Clipboard history** | Searchable, encrypted, on this PC only. Skips password managers and what looks like a secret. |
| **Launcher** | Find and start any installed app, folder or link. |

<table>
<tr>
<td><img src="docs/images/approval.png" alt="Permission request with the complete command"></td>
<td><img src="docs/images/usage.png" alt="AI usage panel"></td>
</tr>
<tr>
<td><img src="docs/images/shelf.png" alt="File shelf"></td>
<td><img src="docs/images/clipboard.png" alt="Clipboard history"></td>
</tr>
</table>

All pictures are screen captures of the real app on Windows, made by the [end-to-end tests](tests/Island.E2E). The music comes from
Microsoft Edge and from a test player that publishes a real Windows media session; the agent and usage data are test messages sent through
the real hook.

## Install

Windows 11, x64 or ARM64.

1. Download the setup for your processor from [Releases](https://github.com/Rsign1279/Windows-Dynamic-Island/releases/latest).
2. Run it. It installs for your account only and needs no administrator rights.
3. Press <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>I</kbd>, or point at the pill.

**The builds are not code-signed.** SmartScreen warns about an unknown publisher; choose *More info*, then *Run anyway*. You can check a
download against `SHA256SUMS` and its build attestation first. A portable zip is available too.

To uninstall, use *Settings > Apps*. It also removes ISLAND's hooks from your agents, and asks whether to delete your data.

## Use

| | |
|---|---|
| Point at the island | A larger preview |
| Click, or <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>I</kbd> | Open what is on it, or Home |
| Right-click, or the house button beside an open panel | Home, with every panel and the settings |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Space</kbd> | Launcher |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd> | Clipboard history |
| Scroll down / up on the island | Expand / put away |
| <kbd>Esc</kbd>, or click elsewhere | Close |

Shortcuts, position, monitor, size, motion, quiet mode and everything else can be changed in the settings.

**Connect a coding agent:** Settings > Coding agents. ISLAND adds a hook to that tool's own settings file, keeps a backup, and removes
only its own entries when you disconnect. Details: [INTEGRATIONS.md](INTEGRATIONS.md).

## Know before you install

- Version 0.1 is new. It was tested on automated Windows Server 2025 (x64) and Windows 11 (ARM64) machines, not on a broad set of PCs.
  [TEST_REPORT.md](TEST_REPORT.md) lists what was tested, and what was not.
- Music was tested with Microsoft Edge and our own test player. Spotify and other players use the same Windows interface but were not tried.
- Gemini CLI requests can be seen but not answered in ISLAND. Cursor is not supported, because it offers no documented way.
- Secret detection in the clipboard is a heuristic and will miss some.
- It takes up to about 125 MB of memory at rest and between 145 and 250 MB once its panels were used, which misses our goal of 150 MB. The first
  start after a restart of the PC can take several seconds. [PERFORMANCE.md](PERFORMANCE.md) has all numbers, met and missed.

## Build and contribute

[docs/BUILDING.md](docs/BUILDING.md) · [CONTRIBUTING.md](CONTRIBUTING.md) · [ARCHITECTURE.md](ARCHITECTURE.md) ·
[DESIGN_SYSTEM.md](DESIGN_SYSTEM.md) · [PERFORMANCE.md](PERFORMANCE.md)

## License

[MIT](LICENSE). Bundled components have their own terms: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). ISLAND is an independent
project, not affiliated with or endorsed by Apple, Microsoft, Anthropic, OpenAI, Google or any music service.
