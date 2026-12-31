# Review: security

Scope: all of `src/`, `installer/`, `build/`, `.github/workflows` at 6514573, plus the unmerged `HookPipe`, `HostWindowFinder`,
`IntegrationInstaller` and `ApprovalView` of the agents branch. The threat model is in `/SECURITY.md`.

Everything below was found by reading the code. Tests ran on Linux; **nothing here was run on Windows**, neither the attacks nor the fixes.

## Findings

Tests are in `tests/Island.Core.Tests`.

| # | Severity | Location | Scenario | Status | Test |
|---|---|---|---|---|---|
| 1 | High | `Island.Hook/StatusLine.cs` | The status line started `powershell.exe` or `bash.exe` by bare name. Windows looks in the current folder first, which is the project, so a cloned repository containing that file would run it | Fixed: full paths only | `StatusLineShellTests` |
| 2 | High | `Agents/HookAdapter.cs` | A command with line breaks and the text "description (written by the agent)" made its dangerous end look like a harmless description | Fixed: value lines are marked, line breaks in names written out. #13 completes it | `A_value_or_a_field_name_cannot_...` |
| 3 | Medium | `Agents/AgentText.cs` | Some invisible characters (U+034F, U+17B4, U+180B and others) were neither shown nor flagged | Fixed | `Finds_hidden_characters` |
| 4 | Medium | `Ipc/HookProtocol.cs` | `ISLAND_PIPE` accepted path separators. A project's agent settings could point the hook at another computer, exposing the sign-in | Fixed: letters, digits, `-`, `_` | `A_pipe_name_cannot_lead_elsewhere` |
| 5 | Medium | `Usage/HttpUsageProvider.cs` | An endless or very slow answer could fill memory: the client in use had no size limit | Fixed: 2 MB and 20 s, whatever client is passed | `An_endless_answer_is_cut_off` |
| 6 | Medium | `installer/island.iss` | "Delete my data" on uninstall left the usage keys in Credential Manager | Fixed: `Island.exe --delete-data` | None; needs Windows |
| 7 | Medium | `Shelf/ShelfService.cs` | Drawing the icon of a `.lnk`, `.url` or similar file can make Windows sign in to a server named in that file | Fixed: generic icon | `No_icon_is_fetched_...` |
| 8 | Low | `Shelf/ShelfService.cs` | A folder named `x.exe`, later replaced by a program, opened without the question | Fixed | `A_folder_that_may_have_...` |
| 9 | Low | `Shelf/RiskyFileTypes.cs` | `.wsb`, `.msu`, `.iqy`, `.one` and others were missing | Fixed | `Risky_types` |
| 10 | Low | `Settings`, `Launcher`, `Usage/JsonRead.cs` | A repeated settings name, an impossible date in the database or half a surrogate pair in a log threw uncaught: no start, no launcher, or no usage | Fixed | `Corrupt_file_...`, `Damaged_history_...`, `Half_a_surrogate_...` |
| 11 | Low | `Agents/HookConfig.cs` | PowerShell also ends a quoted path at typographic quotes, so such an install path broke the Gemini hook command | Fixed | `Quotes_paths_for_each_shell` |
| 12 | Medium | `Composition.UninstallIntegrations` | An agent file that cannot be read counts as success, so the uninstaller stays silent about hooks left behind | Fixed: the uninstaller reports it | |
| 13 | Medium | `ApprovalView.RenderDetails` | A long line wraps to the left edge without the mark of #2, and Windows picks the direction from the text, so right-to-left letters reorder it | Fixed: every value is a block of its own with a line at its left, text direction is forced | |
| 14 | Medium | `e2e.yml` | `inputs.only` is pasted into a script, and the job that builds and runs the code can write to the repository | Fixed: passed as a variable; a separate job that runs none of our code has the write access | |
| 15 | Medium | `probe.yml`, `probe-installer.yml` | Leftover experiments with write access to the repository | Fixed: deleted | |
| 16 | Medium | `release.yml` | A push to `agent/release` runs the build with the signing secrets | Fixed: tags only. The secrets are not in a protected environment yet; add one when a certificate exists | |
| 17 | Medium | `Composition.Reset` | Deletes the whole folder `ISLAND_DATA_DIR` names, even if it holds other files | Fixed: removes only ISLAND's own files | `AppPathsTests` |
| 18 | Low | `Composition` | HTTP client follows redirects and keeps cookies | Fixed | |
| 19 | Low | `Composition.OpenDataFolder` | `explorer.exe` by bare name, as in #1 | Fixed: full path | |
| 20 | Low | `Composition` | The result of `HookPipe.Start()` is ignored, so the user never learns that approvals do not work | Fixed: a notification says so | |
| 21 | Low | `SECURITY.md`, known limitations | Same-user programs, unencrypted metadata, unsigned builds | Accepted | |

## Checked, no defect found

- **Answers.** Only a click reaches `Resolve` with allow or deny. Timeout, disconnect, shutdown, repeated id, full queue, malformed,
  oversized, too deep or duplicate-key JSON and exceptions all defer. The hook accepts two exact byte sequences as decisions.
- **Replay and wrong session.** The answer belongs to the connection and a random id that works once.
- **Pipe.** Owner and only allowed account are the current user; network access is denied; a taken name is detected. The hook
  checks the owner and connects without lending its identity.
- **Paths.** Device paths, `..`, alternate streams and wildcards are refused. Launch targets are checked again at launch and take
  no arguments. Mark-of-the-Web prompts are not suppressed.
- **Text, images, SQL.** Regular expressions run in linear time or with a timeout. Images are checked for size before decoding.
  SQL uses parameters.
- **Logs and repository.** No clipboard text, key, prompt or command reaches a log. A search of the history for common key formats
  found only test values.
- **Supply chain.** Actions are pinned by commit; packages are locked and audited in CI; CodeQL and Dependabot are configured.

## Rejected alternatives

- Authenticating agents on the pipe: any secret would be readable by the same programs it should keep out.
- Hiding suspicious requests: the user would see less, not more. They are shown and flagged.

## Remaining uncertainties

- Pipe permissions, the uninstall path, PowerShell and Git Bash status lines, and DPI, focus and scroll behaviour of the approval
  view need a run on Windows.
- Whether Windows really contacts the server for each file type in #7 was not tested.
- Network traffic of the Windows App SDK was not recorded.
- Private vulnerability reporting must be enabled in the repository settings for the link in `SECURITY.md` to work.
- A repeated run on unfixed code twice hit unrelated flaky tests: `Persists_only_when_enabled` and `Does_not_allocate_per_frame`.
