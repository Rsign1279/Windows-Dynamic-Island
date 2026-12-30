# Review: AI usage

## Proposed solution

- `UsageService` runs each provider in isolation: own schedule, 60 s deadline, never two reads at once, exponential backoff
  to one hour, last good reading kept and marked stale. A provider's `Retry-After` also holds for manual refresh.
- Working: Claude Code, Codex, Gemini CLI (tokens). Working with a user's key: OpenRouter, GitHub Copilot.
  Unsupported with a reason: Cursor, Anthropic API, OpenAI API.
- `CredentialStore` on Windows Credential Manager. `UsageView` with list, details, key entry, peek and compact.

## Wiring (composition root)

    var claude = new ClaudeUsageProvider(paths.Root, log);
    var keys = new CredentialStore(log);
    var usage = new UsageService(UsageProviders.Create(claude, keys, HttpUsageProvider.CreateClient(), log), settings, paths.Root, log);
    usage.ThresholdCrossed += (s, m, _) => { if (settings.Current.NotifyUsage) Post(UsageFormat.Warning(s, m, DateTimeOffset.UtcNow)); };
    usage.Start();
    // for each status line payload from island-hook:  claude.IngestStatusLine(bytes);

`UsageView` reaches key entry and the on-screen hint through `IUsageControl`, which `UsageService` implements. A wrapper
around `IUsageService` has to implement it too, or those two features disappear. No contract file was changed.

## OpenUsage (robinebers/openusage, a46661a, MIT)

Swift app for macOS. Accounts are added in the app (browser OAuth, device code, API keys); its rules say "Never read another
tool's credentials, files, or logs". Its Claude and ChatGPT numbers come from OAuth sign-ins and service endpoints that are
not publicly documented, which our rules exclude, so no provider code could be reused. Ideas adopted, no code copied: the
backoff schedule, a provider's wait outlasting manual refresh, naming Codex windows by duration instead of slot, one warning
for a jump past two levels. TRADEMARK.md: the name may be mentioned; the name or logo must not be used for our features.

## Feasibility and sources

Opened and read:
- https://code.claude.com/docs/en/statusline (`rate_limits` schema, when it is absent), /sessions (transcripts are internal format), /monitoring-usage
- https://github.com/openai/codex at cfbdbdc: `protocol/src/protocol.rs`, `rollout/src/{recorder,policy,compression,tests}.rs`, `history/src/rollout_payload.rs`, `app-server/README.md`
- https://github.com/google-gemini/gemini-cli at d27a931: `docs/cli/session-management.md`, `chatRecordingTypes.ts`, `chatRecordingService.ts`
- https://github.com/OpenRouterTeam/typescript-sdk at edf40f0: `getcurrentkey.ts`, `createkeys.ts`, `config.ts`
- https://github.com/github/docs at 4810584: `billing.json` (REST schema), Copilot billing for individuals
- https://platform.claude.com/docs/en/manage-claude/usage-cost-api and the cost_report reference
- https://github.com/openai/openai-python at bf69c6d: `usage_costs_response.py`
- MicrosoftDocs/sdk-api: wincred `CREDENTIALW`, `CredWriteW`, `CredReadW`, `CredDeleteW`

Seen only as search results (hosts blocked here): openrouter.ai/docs, developers.openai.com, cursor.com/docs.

## Alternatives rejected

- Claude OAuth usage endpoint, Cursor's local database token, Gemini's Code Assist quota call: other apps' credentials or private endpoints.
- `codex app-server` `account/rateLimits/read`: documented and fresher, but starts a process and a network call per refresh. Good later option.
- Claude OpenTelemetry: needs a local OTLP receiver and has no subscription limits.
- Admin cost APIs: official, but an admin key can manage the whole organization. Too much power to hold for a cost figure.
- Price estimates: would need a price table that goes out of date. Omitted.

## Failure modes covered by tests

Duplicate usage lines and copied sessions; growing, partial, truncated, corrupt and 40 MB lines; absurd numbers; idle Claude
sessions repeating old limits; reset passing while shown; jittering reset times; hovering around a threshold; restart; hanging
and throwing providers; 401, 403 as rate limit, 429, redirect, HTML answers; key text with line breaks; listener exceptions.

## Performance (Linux container, Release)

- First scan of 291 MB in 60 logs: 299 ms, 348 ms CPU. Scan with nothing new: about 1 ms, 32 KB allocated.
- Off screen: one pass per interval (default 5 min). File watchers exist only while the panel is open.
- On Windows not measured.

## Security

- Keys: Credential Manager, current user, not roaming. Other programs of the same user can read generic credentials; Windows offers no
  stronger isolation to an unpackaged app. Read per request, never logged, native buffer zeroed (managed strings cannot be).
- HTTPS to fixed addresses, redirects refused, 2 MB and 20 s limits, response bodies never logged or shown.
- Log contents: only ids, times and counters are kept, in memory. State files hold percentages and reset times only.

## How validated

- 82 Core tests for this area plus `tools/typecheck.sh`. Fixtures are built from the schemas cited next to them.
- Claude token total compared with a separate Python count over real transcripts (2.1.358): 604 usage lines, 226 responses,
  3,101,007 tokens in both. Counting lines instead of responses would have been far too high.

## Remaining uncertainties

- Nothing here has run on Windows: the view was only type-checked, the `CredentialStore` tests await CI.
- OpenRouter and Copilot were tested against schemas, not with a real key. Codex and Gemini were tested on constructed logs, not real ones.
- Whether NTFS metadata of a long-open Codex log is current after `FileInfo.Refresh`; if not, that session shows up late.
- Codex may repeat a limit reading with a new timestamp when a session resumes; not determined from the source.
- After switching Claude accounts, a first reading with an earlier reset time is ignored until that session's next response.
