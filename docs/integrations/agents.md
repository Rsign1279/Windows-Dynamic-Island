# Coding agents

ISLAND learns about agents only from hooks: commands that the agent itself runs at documented moments. Each runs
`island-hook.exe`, which passes the event to ISLAND over a named pipe and exits. ISLAND does not read transcripts, screens or
credentials.

| | Claude Code | Codex | Gemini CLI |
|---|---|---|---|
| File that is changed | `~/.claude/settings.json` or `%CLAUDE_CONFIG_DIR%` | `~/.codex/hooks.json` or `%CODEX_HOME%` | `~/.gemini/settings.json` or `%GEMINI_CLI_HOME%` |
| Sessions, state, task, tool | Yes | Yes | Yes |
| Permission request shown | Yes | Yes | Yes |
| Allow or deny in ISLAND | Yes, 2 minutes | Yes, 30 seconds | No, only in Gemini CLI |
| Agent's own prompt meanwhile | Open too; the first answer counts | Appears after ISLAND's | Open |
| Tokens, cost, plan limits | With the status line integration | No (limits: see `usage.md`) | No |
| Needed after connecting | Start a new session | Trust the hooks with `/hooks` in Codex | Restart Gemini CLI |
| Minimum version | 2.1.140 | Not determined; tested with 0.180.0 | Not determined; tested with 0.74.1 |

## Connecting and removing

Only the Connect button in Settings changes these files. ISLAND then

- refuses a file that is not strict JSON (comments included) or whose `hooks` section has an unexpected structure;
- saves a copy next to the file, `….island-backup-<time>`, and keeps the five newest;
- adds its own entries and leaves all others, their order, indentation, line endings and byte order mark;
- replaces the file in one step, and stops if another program changed it in the meantime.

Remove takes out ISLAND's entries only, wherever ISLAND was installed when they were added. Uninstalling ISLAND does the same.

**Claude Code versions.** Up to 2.1.90 at least, one event name that Claude Code does not know makes it ignore every hook in the
file, the user's own too. ISLAND therefore asks `claude --version`: an older version than 2.1.140 is refused; if the version
cannot be read, only events that 2.0.76 already knew are installed. If you go back to an old version later, press Remove first.

**Codex on Windows.** Codex runs hooks with PowerShell, or with `cmd` if it finds none. ISLAND writes a line that both accept, such as
`C:\Users\"Ann Lee\Island\island-hook.exe" codex`. If the path contains `$`, `%`, a backtick or a double quote, Connect is refused.

**Status line.** Claude Code has one status line command. ISLAND puts itself in front and runs yours, with the same input, so its
output does not change. Without one, ISLAND shows model, folder and limits. Removing restores the original setting.

## What the states mean

A state is only shown when an event establishes it. "Running tests" needs a command that starts a known test runner; anything else
is "Using a tool". An event ISLAND does not know changes nothing. "Disconnected" means that the agent's process ended without
saying goodbye, or, if the process could not be watched, 30 minutes without news.

## Approvals

- **Nothing is ever allowed automatically.** Timeout, closing ISLAND, a broken connection, a full queue or malformed data all end
  without an answer, and the agent asks as if ISLAND were not there. In Claude Code's `-p` mode that means the call is denied.
- Allow works only after the complete request was on screen to its end for 0.6 seconds. A new request never replaces the one being read.
- Characters that are invisible or change the direction of text are shown as codes such as `⟦U+202E⟧`.
- A request that is too large to show completely can only be answered in the agent.
- The marking of dangerous commands is a hint for the eye. A request without it is **not** known to be safe.
- ISLAND shows what the hook reported. Another program running as you could send false events; see `/SECURITY.md`.

## Not supported

| | Why |
|---|---|
| GitHub Copilot CLI | Its `permissionRequest` hook runs for every call, before Copilot's own rules, so ISLAND would ask about calls that need no approval |
| Cursor | Its hook documentation could not be read from the build environment, so nothing was verified |
| OpenCode | Needs a JavaScript plugin inside OpenCode |
| Agents in WSL, containers or on other computers | They cannot reach the pipe |

"Open session" brings the window forward but cannot choose the tab in Windows Terminal.

## Protocol

One connection per hook call. Each message is a 4-byte little-endian length and strict UTF-8 JSON, at most 512 KiB:

    {"v":1,"provider":"claude","kind":"event|permission|statusline","ts":<ms>,"pid":…,"started":<ms>,"truncated":true,"payload":{…}}

Only `permission` gets a reply: `{"v":1,"verdict":"allow|deny|defer"}`. Anything else counts as defer. For the other kinds ISLAND
closes the connection once it has the message; the hook waits for that for up to 0.5 seconds. The hook sends only the
fields that are shown, cut to 1,000 characters, except the input of a permission request. The pipe is
`island-agents-1-<user SID>-<logon session>`; `ISLAND_PIPE` overrides the name for tests.

## Running the real Claude Code against a scripted model

No account or network is needed. This works because `PermissionRequest` hooks also run with `-p` (checked with 2.1.358 on Linux):

    npm install --prefix <dir> @anthropic-ai/claude-code@2.1.358
    node tests/e2e/mock-anthropic.mjs 8977 "echo hi > made.txt"

    # environment for ISLAND and for Claude Code. The folder must exist, or ISLAND reports "not found":
    CLAUDE_CONFIG_DIR=<empty folder>
    # environment for Claude Code only:
    ANTHROPIC_BASE_URL=http://127.0.0.1:8977  ANTHROPIC_API_KEY=dummy  CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1

    # after connecting the integration, in an empty folder, with standard input closed:
    claude -p "Please run it" --permission-mode default --output-format json

`--permission-mode default` matters: the default mode of 2.1.358 is automatic and asks nothing. The command must be one that Claude
Code does not consider harmless; `sleep 20`, for example, ran without a request.

| Answer in ISLAND | `made.txt` | `permission_denials` in the output |
|---|---|---|
| Allow once | exists | empty |
| Deny | missing | one entry |
| None, or ISLAND closed | missing | one entry |

`<dir>/node_modules/.bin` should be in ISLAND's `PATH`, so that it can read the version. For an interactive window, put
`hasCompletedOnboarding`, `customApiKeyResponses.approved` (the last 20 characters of the key) and
`projects.<folder>.hasTrustDialogAccepted` into `.claude.json` in the configuration folder, and pass the prompt as an argument without `-p`.
