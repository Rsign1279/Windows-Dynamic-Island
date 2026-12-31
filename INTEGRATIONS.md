# Integrations

What ISLAND connects to, how, and what it cannot do. Whether each one was actually tested, and where, is in
[TEST_REPORT.md](TEST_REPORT.md). Network connections and stored data are listed in [SECURITY.md](SECURITY.md).

## Music and video

ISLAND uses the media sessions that Windows itself offers (`GlobalSystemMediaTransportControlsSessionManager`), the same source as
the media controls in the Windows volume panel. It works with any app that publishes a session, without an account or a key. There is
no code for a specific player, so an app that does not publish a session cannot appear.

| | Source | Limits |
|---|---|---|
| Title, artist, album, artwork | Media session | Whatever the app publishes. Missing artwork shows a neutral tile. |
| Play, pause, next, previous, seek | Media session | A button is disabled when the app says it does not support the command. |
| Position | Media session timeline | Extrapolated between updates. Some apps report it late or not at all. |
| App volume | Core Audio session of the player's process | Only when the session can be matched to a process. |
| Visualizer | WASAPI loopback of the player, else of the whole system | "Decorative" in Settings animates without listening. With no audio device the bars stay flat. |

Audio is reduced to band levels in memory. It is never recorded, stored or sent.

## Coding agents

ISLAND receives events from the tools' own documented hooks. Nothing is installed until you turn an integration on in
**Settings > Coding agents**. Turning it off removes only ISLAND's entries, and uninstalling ISLAND removes them all.

| Tool | Status and activity | Approve or deny in ISLAND | Changes this file |
|---|---|---|---|
| Claude Code | Yes | Yes, through its `PermissionRequest` hook | `~/.claude/settings.json` |
| Codex | Yes, after you trust the hooks with `/hooks` | Yes, for up to 30 seconds | `~/.codex/hooks.json` |
| Gemini CLI | Yes | No. It has no way to accept an answer from another program | `~/.gemini/settings.json` |
| Cursor and others | No | No | - |

ISLAND never decides by itself. If you do nothing, close the panel, or ISLAND is not running, the tool shows its own prompt as if
ISLAND were not there. How the connection works: [docs/integrations/agents.md](docs/integrations/agents.md).

## AI usage

| Tool or service | Status | Percentages |
|---|---|---|
| Claude Code | Works. Limits need the status line integration | Yes, as reported by Claude Code |
| Codex | Works without setup | Yes, as reported by the server |
| Gemini CLI | Tokens only | No, it stores none |
| GitHub Copilot | Needs your own token | No, GitHub does not report the allowance |
| OpenRouter | Needs your own key | Only for a key with a limit |
| Cursor, Anthropic API, OpenAI API | Not supported; the panel says why | - |

ISLAND never calculates a percentage that a provider did not report. Sources, setup and the meaning of *verified*, *estimated*, *stale*
and *unavailable*: [docs/integrations/usage.md](docs/integrations/usage.md).

The idea of one panel for many providers comes from [OpenUsage](https://github.com/robinebers/openusage) (MIT). No code was copied from it.

## Windows

| Feature | Mechanism |
|---|---|
| File shelf | Standard OLE drag and drop. The shelf stores references, never copies, and never opens a file by itself. |
| Clipboard history | `AddClipboardFormatListener`. Honors the formats that password managers use to opt out. |
| Launcher | The Windows `AppsFolder`, which includes desktop and Store apps, opened through the shell. |
| Start at sign-in | A value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. |
| Keys for usage providers | Windows Credential Manager. |
