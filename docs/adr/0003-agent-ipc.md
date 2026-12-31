# ADR 0003: Agent IPC

Status: accepted · 2026-12-30

## Decision

Coding agents start `island-hook.exe`, a small native-AOT program, as a hook. It reads the hook input from standard input,
sends one message over a named pipe to the running app, and exits. For an approval request it keeps the connection open and
waits for the answer.

**The hook fails open to the agent, never to "allow".** If Island is closed, busy, slow or broken, the hook prints nothing and
exits 0, and the agent shows its own prompt. Only an explicit click produces Allow or Deny.

| Alternative | Why not |
|---|---|
| Local HTTP server | Any process of any user on the PC can connect, and web pages can try. Needs a port and a token. |
| Files watched by the app | No request and reply, leaves payloads on disk |
| COM or gRPC | More code and dependencies for one message |
| Reading agent transcripts only | Undocumented formats, delayed, and cannot answer approvals. Still useful as a fallback for status. |

## Pipe security

`PipeOptions.CurrentUserOnly` is not enough, as the .NET 10 source shows:

- **It uses the token's `Owner`, not its `User`.** In an elevated process Windows normally sets the owner to the
  Administrators group (general Windows behavior, not tested here). An
  agent in an elevated terminal would refuse to talk to a normal Island (`UnauthorizedAccessException`), and a server started
  with such a token would grant access to all administrators.
- **It does not reject remote clients.** .NET never sets `PIPE_REJECT_REMOTE_CLIENTS`; only the ACL protects the pipe.

So the server must:
- create the pipe with `NamedPipeServerStreamAcl.Create` and an explicit `PipeSecurity`: owner = `WindowsIdentity.User`, allow
  that SID, deny the NETWORK SID;
- pass `PipeOptions.FirstPipeInstance` for the first instance and refuse to start IPC if the name is taken, so another process
  cannot already hold the name;
- put the user SID and the session id in the name, so the same user in two sessions does not collide.

The client must, after connecting, check that the pipe's owner is `WindowsIdentity.User`, and otherwise exit as if Island were
closed. This keeps another user from collecting events with a pipe of the same name.

**Not a security boundary:** another program running as the same user can send false events or imitate the server. It could
also edit the agent's configuration directly. The UI must therefore label a request with what the hook reported and never
present it as verified.

## Protocol

- One connection per hook call. A 4-byte little-endian length, then that many bytes of UTF-8 JSON: a request, then at most one
  reply. The length lets the server refuse a message that is too large before reading it.
- The message has a protocol version. An unknown version gets no reply, so the agent prompts as usual.
- Limits, enforced by the server: 512 KB per message, 5 s to receive it, 64 connections, and the number of pending approvals.
  Over a limit, close the connection.
- The hook sends only the fields the UI needs, each shortened. Tool input can contain whole files.
- Parse with source-generated `System.Text.Json`. Treat every string as untrusted: show it as plain text, never pass it to a
  shell, never log it.

## Approval lifetime

- The open connection is the lease. If the agent or terminal closes, the server sees the disconnect and withdraws the card.
- The request carries a deadline that is shorter than the agent's own hook timeout, so Island gives up first and the agent
  can still prompt.
- Timeout, disconnect and app exit all resolve to `Defer`. If quiet settings hide the request, defer at once instead of
  making the agent wait for a card nobody sees.
- `Resolve` is accepted once per request id. A late click must say that the request has expired.

## Latency

A hook can run on every tool call, so its cost is paid many times.

- **Connect with a timeout of 0.** With no pipe present, .NET's `Connect(timeout)` retries until the timeout has passed. A
  200 ms timeout would therefore add 200 ms to each tool call whenever Island is closed. `Connect(0)` makes one attempt.
- If the pipe exists but is busy, keep several server instances waiting rather than retrying in the client.
- Status events have no reply. The hook only waits until the server has closed the connection, at most 0.5 s, because Windows
  drops an unread message when the hook exits first.
- Budget: under 50 ms for a status event, measured on Windows including process start. Measurements are in
  [PERFORMANCE.md](../../PERFORMANCE.md).

## Consequences

- No open port, no service and no elevation.
- Every agent needs its own hook configuration, which the user installs explicitly (`IAgentIntegrationManager`).
- Windows tests required: normal round trip; Island closed; client disconnects while waiting; oversized and malformed input;
  name already taken. The elevated-client case needs a manual test, because the runner's account is an administrator.

## Sources

- https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.IO.Pipes/src/System/IO/Pipes/NamedPipeServerStream.Windows.cs
- `NamedPipeClientStream.Windows.cs`, `NamedPipeClientStream.cs` and `PipeOptions.cs` in the same folder
- https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/docs/sdk-api-src/content/namedpipeapi/nf-namedpipeapi-createnamedpipew.md
- https://raw.githubusercontent.com/MicrosoftDocs/win32/docs/desktop-src/ipc/named-pipe-security-and-access-rights.md
- https://code.claude.com/docs/en/hooks, seen only through a search summary
