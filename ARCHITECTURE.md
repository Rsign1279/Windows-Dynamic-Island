# Architecture

ISLAND is one desktop process plus a small hook program. It has no service, no driver and no open network port.
Decisions and their evidence are in [docs/adr](docs/adr).

## Components

```mermaid
flowchart TB
  subgraph app["Island.exe (one per user session)"]
    subgraph ui["Island.App: WinUI 3, code-only"]
      shell["Shell<br/>window, region, springs"]
      views["Views<br/>one IslandView per activity kind"]
    end
    subgraph core["Island.Core: no Windows types"]
      sched["Activity scheduler"]
      logic["Agent sessions, usage, clipboard,<br/>shelf, launcher and settings logic"]
      contracts["Interfaces and models"]
    end
    subgraph win["Island.Windows: WinRT and Win32"]
      media["Media sessions and audio capture"]
      sys["Clipboard, icons, hotkeys, launching"]
      pipe["Named pipe server"]
    end
  end
  agent["Coding agent"] -->|runs| hook["island-hook.exe"]
  hook <-->|"named pipe, one JSON line each way"| pipe
  shell --> views
  views -->|AppServices| contracts
  sched -->|IslandPresentation| shell
  logic --> sched
  media -.implements.-> contracts
  sys -.implements.-> contracts
  pipe --> logic
  logic <--> db[("SQLite and settings.json")]
  logic <-->|"HTTPS or local files"| providers["AI usage sources"]
```

| Project | May depend on | Holds |
|---|---|---|
| `Island.Core` | .NET only | All decisions: priorities, state, parsing, storage. Tested on any OS |
| `Island.Windows` | Core | Thin wrappers around Windows APIs that implement Core interfaces. No UI types |
| `Island.App` | Core, Windows | Window, views, and the composition root that builds everything |
| `Island.Hook` | .NET only | The relay that agents run |

Views receive interfaces through `AppServices` and never reference a class from `Island.Windows`.

## Threads

| Thread | Work | Rule |
|---|---|---|
| UI (STA) | Window messages, XAML, region updates, scheduler output | Never blocks on disk, network or IPC |
| Compositor (native, in our process) | Springs and drawing | Keeps running while the UI thread is busy. The app cannot read animated values back from it |
| Thread pool | Usage requests, SQLite, pipe connections, decoding, WinRT events | Services may raise events here |
| Audio capture | WASAPI loopback | Runs only while a visualizer is on screen |

Services raise events on any thread. Views move to the UI thread with `DispatcherQueue`, subscribe in `Activate` and
unsubscribe in `Deactivate`. Shared state is published as immutable records.

## Data flow

1. A source changes: a media session, a hook message, a clipboard update or a finished usage request.
2. The service turns it into an immutable model and raises an event.
3. Code in Core decides whether it deserves attention and posts or withdraws an `Activity`.
4. The scheduler produces one `IslandPresentation`: the primary activity, its size, and small satellites.
5. The shell picks the view, asks for `PreferredSize`, grows the window region, and starts the springs.
6. When the springs settle, the shell shrinks the region to the new shape.

An approval travels the other way: a click calls `IAgentService.Resolve`, the pipe server writes the reply, the hook prints
the agent's decision format and exits. Anything other than a click resolves to `Defer`, and the agent asks for itself.

## Activity scheduling

`ActivityBridge` turns service events into activities; `ActivityScheduler` decides which one is on the island. Views and
services never decide this themselves. Both are platform-neutral and unit-tested.

| Priority | Activity | Shown as | Lifetime |
|---|---|---|---|
| UserInteraction | A panel the user opened, or a drag in progress | Expanded, or the drop target | Until closed |
| Approval | An agent waits for permission | Peek card | Until answered or expired |
| Failure | An agent failed or is blocked | Peek | 8 s |
| Question | An agent waits for input | Peek | 8 s |
| UsageWarning | A usage threshold was crossed | Peek | 8 s |
| Completion | Tasks finished, short messages | Peek | 4 to 5 s |
| Ambient | Music, working agents | Compact | While it lasts |

- **Interruption.** Higher priority replaces lower. Equal priority: the newest wins, except approvals, which are answered in
  order so that a new request can never swap the one being read.
- **User sessions are never interrupted.** Anything that arrives while a panel is open appears as a satellite pill or waits.
- **Queuing.** A transient's lifetime runs only while it is on screen and not hovered, so nothing expires unseen. At most 12
  wait; beyond that the least important, oldest one is dropped. Tasks that finish together become one message.
- **Restoration.** When the primary ends, the next live activity returns by itself. Ending a drag returns to the panel it covered.
- **Dismissal.** Dismissing an ongoing activity turns it into a satellite; it comes back only if its priority rises.
- **Quiet mode and fullscreen** filter what is shown and never discard ongoing work. A withheld approval stays visible as a
  satellite in quiet mode, and in fullscreen it is shown unless the user chose to hide everything.

## Storage and privacy

Data stays in `%LOCALAPPDATA%\Island` (`AppPaths`; `ISLAND_DATA_DIR` overrides it): `settings.json`, `island.db` and `logs`.
There is no telemetry. The only network requests are those of the usage providers the user leaves enabled. Logs hold counts,
kinds and error types, never clipboard text, prompts, commands, credentials or file contents.

## Adding a usage provider

1. Implement `IUsageProvider` in `src/Island.Core/Usage`. Use a stable, lower-case `Id`; it is stored in
   `DisabledUsageProviders`.
2. Do not throw for expected failures. Return a snapshot with `NotDetected`, `AuthenticationRequired`, `RateLimited`,
   `Offline` or `Error`.
3. Choose `MetricKind` and `MetricConfidence` honestly. A subscription window, a token count and an API bill are different
   things. Use `Verified` only for numbers the provider reports and `Estimated` for anything calculated.
4. Set `AsOf` to when the provider produced the data, and `Source` to a sentence a user can understand.
5. Read credentials only from where the provider's own tool keeps them. Never copy or log them.
6. Test in `Island.Core.Tests` with recorded, anonymized responses, including malformed, oversized and signed-out ones.
7. Register it in the composition root in `Island.App`. The UI needs no change.

If a provider has no usable source, register it as `Unsupported` with the reason. Never show invented numbers.

## Adding an agent adapter

1. Find a documented event source, usually hooks. Record the documentation URL and the tool version you checked.
2. Add a value to `AgentProvider` if needed.
3. Write a pure function in `src/Island.Core/Agents` that maps the tool's payload to `AgentEvent`. Leave a field null when the
   tool did not report it, and use `AgentState.Unknown` for events you do not recognize.
4. For approvals, set `SupportsDirectDecision` only if the tool documents a way to return a decision. Otherwise the card may
   only focus the tool's own window.
5. Add install, repair and uninstall to the integration manager. Show the file that changes, back it up, change only Island's
   own entries, and leave an unreadable file alone.
6. Test with real recorded payloads plus missing fields, wrong types, very long strings and unknown events.

See [ADR 0003](docs/adr/0003-agent-ipc.md) for the pipe, its security and its time limits.
