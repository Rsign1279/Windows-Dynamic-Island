# Review: agent observability

## Proposed solution

- **Hook relay** (`Island.Hook`, native AOT): passes hook input to ISLAND over a named pipe. Exits 0 without output on any problem.
- **Core**: adapters for Claude Code, Codex and Gemini CLI, session registry, approval broker, `ApprovalReview` (rules for the
  Allow button), configuration editor. All of it runs and is tested without Windows.
- **Windows**: `HookPipe` (access list, first instance), `HostWindowFinder`, `IntegrationInstaller`.
- **Views**: `AgentsView`, `ApprovalView`. User documentation: `docs/integrations/agents.md`.

## Feasibility: what ran against the real programs

On Linux, with local scripted model servers, isolated configuration, the native relay and the configuration written by the
installer. Events that really reached the relay:

| Program | Events that fired | Decision |
|---|---|---|
| Claude Code 2.1.358 | SessionStart, UserPromptSubmit, PreToolUse, PermissionRequest, PostToolUse, Stop, Interrupt, SessionEnd, status line | Allow ran the command, Deny did not; both in the terminal UI and with `-p` |
| Codex 0.180.0 | SessionStart, UserPromptSubmit, PreToolUse, PermissionRequest, PostToolUse, Stop, SessionEnd | Allow and Deny honored |
| Gemini CLI 0.74.1 | SessionStart, BeforeAgent, BeforeTool, Notification (ToolPermission), AfterTool, AfterAgent, SessionEnd, PreCompress | Not possible; the card went away once answered in the terminal |

- Codex ran with `--dangerously-bypass-hook-trust`; the `/hooks` trust step was not tried.
- **Never seen firing**, implemented from documentation or source only: Claude PostToolUseFailure, PermissionDenied, Notification,
  Elicitation, ElicitationResult, PreCompact, PostCompact, StopFailure; Codex PreCompact, PostCompact, Interrupt.
- Claude Code 2.0.76, 2.1.52, 2.1.69, 2.1.80, 2.1.90, 2.1.101, 2.1.110, 2.1.119, 2.1.129, 2.1.140, 2.1.160 and 2.1.200 were run
  only to see how they treat unknown events or `args`. Unknown event: all hooks ignored up to 2.1.90, fine from 2.1.101.
  `args`: dropped up to 2.1.129, passed from 2.1.140.
- In Claude Code the hook runs beside its own prompt and is not stopped when the user answers there, so ISLAND withdraws the card
  on later events. In Codex the hook blocks the prompt, hence the 30 seconds.

## Sources

- https://code.claude.com/docs/en/hooks.md, https://code.claude.com/docs/en/statusline.md
- openai/codex at cfbdbdc: `codex-rs/hooks` (`command_runner.rs` also at rust-v0.180.0), `codex-rs/protocol/src/hooks.rs`, `codex-rs/features/src/lib.rs`
- google-gemini/gemini-cli at d27a931: `docs/hooks/reference.md`, `hookRunner.ts`, `shell-utils.ts`, `settings.ts`
- github/docs: `content/copilot/reference/hooks-reference.md`; dotnet/runtime v10.0.0: `System.IO.Pipes`
- microsoft/terminal main: `ConsoleArguments.cpp`, `exemain.cpp`, `IoDispatchers.cpp`, `windowio.cpp` (who owns a console window)
- Not reachable: cursor.com, developers.openai.com, the OpenCode plugin page

## Alternatives rejected

- `PipeOptions.CurrentUserOnly`: compares the token owner, which breaks elevated terminals, and does not refuse remote clients.
- One JSON object per line, as ADR 0003 says: a length prefix allows refusing a message before reading it. The ADR needs updating.
- Codex `notify`: marked for removal upstream, and reports only the end of a turn.
- Trusting Codex hooks on the user's behalf, or `--` with the old status line command: the first bypasses a safety step, the second
  cannot be quoted for Git Bash and PowerShell alike.

## Failure modes

| Failure | Result |
|---|---|
| ISLAND closed, stuck or restarted | The agent prompts as usual. Running sessions reappear with their next event |
| Pipe name taken | `HookPipe.Start()` returns false; integrations are off |
| Agent killed | Process watch marks it disconnected; without a watch, 30 minutes of silence |
| Events overtake each other | Ordered by the time the hook started; older ones do not change the state |
| Configuration malformed or changed meanwhile | Nothing is written |
| Island deleted without its uninstaller | Agents report a failing hook until the entries are removed |

## Performance

Linux, native relay (2.8 MB): 100 calls with ISLAND closed took 0.31 s, so about 3 ms each. The coordinator measured 11 to 22 ms per
call on Windows runners. Frequent Claude Code events run in the background. Codex and Gemini CLI wait for each hook and
start PowerShell for it on Windows; that delay was not measured. If ISLAND hangs, each event costs the agent up to 1.5 seconds.

## Security

Only a click on Allow, after the whole request was visible, produces an allow. The answer is bound to one connection and one random id.
Prompts, commands and paths are neither logged nor stored. Rest: `docs/reviews/security.md`. Its finding 13 is fixed: every value sits
in its own block with a line at the left edge, labels use another font, and text runs left to right.

## How validated

- `tests/Island.Core.Tests/Agents`: protocol, server, adapters, registry, approvals, review rules, configuration editor, and the real
  relay process end to end, including closed, hanging-up and lying servers. Passed on Linux. The end-to-end part also passed
  60 times in a row with the native build (and 8 times after the changes below), after a rare broken pipe found that way was fixed (the relay left without reading its input
  when it got no arguments).
- `tests/Island.Windows.Tests/Agents`: access list, foreign owner, taken name, commands through cmd, PowerShell and Git Bash, window
  lookup. The three failures below aside, run by CI only, not by me. The foreign-owner test needs an elevated account, as on GitHub runners.
- Both views: **compiled only**, never seen by me.

First Windows CI run (42e9c7c), three failures:

| Failure | Finding | State |
|---|---|---|
| Codex command in a folder with spaces and `&` | Real defect, and wider: PowerShell, which Codex normally uses, rejects a line that starts with a quoted path, so any space was enough. Reproduced with PowerShell 7.5.4 on Linux | New line parses and runs there; `cmd` and Windows PowerShell 5.1 left to CI |
| Console window not found | Probably the test: by its source, `conhost.exe` becomes a pseudo console when it gets the redirected handles of the test host | Reasoned only. Test starts it through the shell, covers both ways of searching and reports details |
| One event missing, once | Not reproduced. Two ways to lose an event found by reading: the server gave up 2 s after connecting, while the hook still prepared its message; and Windows drops a client that leaves before it is accepted | Limit is 5 s, the hook waits for the server to close, 16 instead of 4 waiting instances |

## Remaining uncertainties

- Everything specific to Windows above; also an elevated agent with a normal ISLAND, and focusing Windows Terminal, VS Code and Cursor.
- If an old Claude Code is used beside a new one (for example inside an editor extension), it would ignore all hooks in the shared file.
- Hook formats may change; an unknown event leaves the state as it is.
