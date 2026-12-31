# Security

## Reporting a vulnerability

Report it privately at https://github.com/Rsign1279/Windows-Dynamic-Island/security/advisories/new, not in a public issue.
Include the version, the steps and what an attacker gains. Leave out real keys, prompts and clipboard contents. Only the latest
release gets fixes.

## Threat model

ISLAND runs as the signed-in user, never asks for administrator rights and has no server or account of its own.

| Crosses the boundary into ISLAND | Trusted? | What stands in between |
|---|---|---|
| Hook messages from coding agents | No | Pipe open to the current user only and closed to the network; size, depth, field and time limits |
| What an agent wants to run | No | Shown complete with hidden characters written out; see [Agent approvals](#agent-approvals) |
| Track titles, artwork, window titles | No | Text is cut and cleaned; artwork is limited to 8 MB and 40 megapixels |
| Clipboard contents | No | Size limits; never run or opened by themselves |
| Dropped files, shortcuts | No | Only references are kept. Nothing opens without a click, and types that can run code ask first |
| Answers from usage services | No | HTTPS, 2 MB, 20 seconds; only expected fields are read |
| Agent log files, settings, database | No | Damaged content is skipped or reset |
| Other programs of the same user | **Yes** | Nothing. See [Known limitations](#known-limitations) |
| Other users and computers | No | Windows access control on the pipe, the profile folder and Credential Manager |

## Network connections

These are all the addresses in the source. A test compares them with the list shown under Settings > Privacy and data.

| Host | When | Purpose | Sent | Turn off |
|---|---|---|---|---|
| `api.github.com` | After you add a token: every 5 minutes (adjustable) and on refresh | Your GitHub Copilot usage (`/user`, `/users/{login}/settings/billing/ai_credit/usage`) | The token, your login, year and month, `User-Agent: Island/1.0` | Remove the token, or switch the service off |
| `openrouter.ai` | After you add a key: as above | Usage of that key (`/api/v1/key`) | The key, `User-Agent: Island/1.0` | Remove the key, or switch the service off |

Without a key ISLAND connects to neither. It has no telemetry, crash reports, update check or advertising.

Traffic that others cause on ISLAND's behalf:

- A website shortcut opens in your browser when you choose it.
- Files and folders on a network share are looked up there, with your Windows sign-in, once you add them to the shelf.
- Windows may contact certificate authorities while it checks a TLS certificate.
- The Windows App SDK, which draws the interface, is a Microsoft component whose license allows data collection. ISLAND does not
  use it for that, but we have not recorded its traffic.

## What is stored

In `%LOCALAPPDATA%\Island`, unless noted. The folder has the permissions of your profile.

| Data | Where | Protection |
|---|---|---|
| Usage keys | Windows Credential Manager, `ISLAND/usage/...` | Windows, per user. Never written to files or logs |
| Clipboard history: 7 days, 200 items by default | `island.db` | Contents encrypted with DPAPI for your account. Type, size, time, pin, image dimensions and source program are **not** encrypted |
| Launch history: last 200 | `island.db` | **Not encrypted** |
| Shelf paths, only if you keep the shelf | `island.db` | **Not encrypted** |
| Settings, pins, shortcuts | `settings.json` and backups | **Not encrypted** |
| Last usage readings and warnings | `usage-claude.json`, `usage-alerts.json` | **Not encrypted**; percentages and amounts |
| Diagnostic log, off by default | `logs\island.log` | No contents, keys, prompts or commands. Errors are reduced to type, code and stack |
| Crash log, always on | `logs\errors.log` | The same reduction |
| Agent sessions and requests | Memory only | Gone when ISLAND closes |
| Backups of agent settings, last 5 | Next to the agent's file, `*.island-backup-*` | A copy: whatever secrets that file held are in it too |

ISLAND reads the session logs of Claude Code, Codex and Gemini CLI for token counts. It does not read their credentials.

Clipboard entries marked as private by the program that copied them, from excluded programs, or that look like a secret are not
kept. "Delete all local data" removes these files and the saved keys. Agent hooks are removed separately, in the settings or by the
uninstaller.

## Agent approvals

What the code guarantees:

- Only the **Allow once** and **Deny** buttons decide. There is no automatic approval and no setting for one.
- Allow becomes available only after the details were opened, shown to the end, and for at least 0.6 seconds.
- Everything else leaves the decision to the agent's own prompt: no answer in time (Claude Code 120 seconds, Codex 30), ISLAND
  closed or crashed, a lost connection, a damaged or oversized message, approvals switched off, silent mode.
- An answer goes back on the connection the request came from, once. It cannot reach another session.
- A request that cannot be shown completely cannot be decided in ISLAND.
- Hidden and direction-changing characters are written out, such as `⟦U+202E⟧`, and every line of a value starts with a bar, which
  sets it apart from the labels.
- The hook sends nothing unless the pipe belongs to the current user.

Limits:

- The agent describes the request; ISLAND cannot check what it does afterwards.
- The warning about dangerous commands is a list of known patterns. No warning does not mean safe.
- Letters that look alike, and right-to-left scripts, can still mislead. A line that is too long for the window continues without a
  new bar.
- Gemini CLI requests are shown, but can only be answered in Gemini CLI.

## Known limitations

- Programs running as you are inside the trust boundary. They can send false agent events, change agent settings, read what DPAPI
  and Credential Manager protect for you, and take ISLAND's place on the pipe while it is closed. That includes answering for an
  agent that runs elevated, so do not combine elevated agents with ISLAND's approvals.
- Another user of the same PC can occupy the pipe's name. Agents then use their own prompts; nothing is disclosed.
- Secret detection is a heuristic. It misses secrets that look like ordinary text.
- Windows creates thumbnails for shelf files, using whatever file handlers are installed.
- Releases are signed only when a certificate is configured; the release notes say so. Otherwise check the SHA-256 sums and the
  build attestation.
- The uninstaller finds agent settings in their usual folders and those named by environment variables it can see. Hooks elsewhere,
  and those of a portable copy that was simply deleted, stay behind until you remove them.
- Keep a portable copy in a folder only you can write to: Windows loads libraries from the program's own folder.
