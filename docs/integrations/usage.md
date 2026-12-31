# AI usage integrations

Island shows usage only when a tool stores it on this PC, or when a provider documents an API for it. It never reads
another application's tokens or credential files, never calls undocumented endpoints, and never estimates a percentage.

| Provider | Status | What you see | Source |
|---|---|---|---|
| Claude Code | Works, needs the status line for limits | 5-hour, weekly and gateway spend limits; tokens today and in the last 5 hours | Status line JSON; session logs in `~/.claude/projects` |
| Codex | Works without setup | Whatever limits the server reported (usually 5-hour and weekly), credits, spend limit, tokens | Session logs in `~/.codex/sessions` |
| Gemini CLI | Tokens only | Tokens today and in the last 5 hours | Session files in `~/.gemini/tmp/*/chats` |
| GitHub Copilot | Needs a token | AI credits and amount billed this month | GitHub billing REST API |
| OpenRouter | Needs a key | Key limit, spending today, this week, this month | `GET /api/v1/key` |
| Cursor | Not supported | - | Usage is documented for team administrators only |
| Anthropic API, OpenAI API | Not supported | - | Cost reports need an organization admin key, see below |

## Connecting

- **Claude Code limits**: connect the status line in Settings. Claude Code then hands the documented status line JSON to
  `island-hook statusline` after each response. Limits exist only on Pro, Max and Ultra plans or behind a gateway.
- **GitHub Copilot**: create a fine-grained personal access token with only the account permission "Plan: read". Plans
  paid by an organization are not in this report. GitHub does not report the allowance, so there is no percentage.
- **OpenRouter**: use the API key whose usage you want to see. A percentage appears only if the key has a limit.

Keys are entered in the usage panel and kept in Windows Credential Manager for your account on this PC. Each is sent only
to its own provider.

## What the words mean

- **Verified**: a number the provider or its tool reported. **Estimated**: the provider itself calls it an estimate.
  **Unavailable**: there is no valid number, for example because the window has reset since the last reading.
- **Current** / **Stale**: stale means the reading is over an hour old or the last refresh failed. Coding agents report
  limits only while you use them, so usage on another device does not show until the next response on this PC.
- **Tokens** are new input plus output. Input read from the cache is listed separately. Counts cover this PC only.

## Known limits

- Claude Code documents its log format as internal, so a new version may break the token counts. Unknown lines are skipped.
- Agents that run inside WSL keep their logs in the Linux file system, which Island does not read.
- Codex versions that do not write `token_usage_record` lines show limits but no token count. Compressed (`.zst`) logs are skipped.
- `CLAUDE_CONFIG_DIR` and `CODEX_HOME` are honored if they are set for your Windows account.

## Adding a provider

Implement `IUsageProvider` and add it in `UsageProviders.Create`. For a documented HTTP API derive from
`HttpUsageProvider`, which handles the key, `Retry-After`, timeouts and size limits. Providers that read files implement
`IFileUsageProvider`; their folders are watched only while the panel is open.
