# Media integration review

## Proposed solution
- **Core/Media** (pure, unit-tested): `TrackCoordinator` turns raw reports into consistent snapshots; `PlaybackClock` extrapolates and
  validates positions; `PaletteExtractor` (OKLab k-means); `ArtworkCache` (LRU, 24 items / 16 MB); `SpectrumAnalyzer` (2048-point FFT,
  log bands); `AppIdentity` (app ids to names and executables).
- **Windows/Media**: `MediaService` over `GlobalSystemMediaTransportControlsSessionManager`; `AppAudioSessions` matches a session to Core Audio
  sessions for volume and for the loopback target; `SpectrumService` captures process loopback, else system loopback, else nothing.
  COM interop is source-generated (`[GeneratedComInterface]`), no third-party library.
- **App/Views/Media**: `MediaView`, `WaveformVisualizer`, `LineSlider`.
- **tests/Island.TestMediaPlayer**: test tool that publishes a real media session from its own process.

Timing rules in `TrackCoordinator`: a new track waits up to 150 ms for its artwork; blank metadata is held back for 1.2 s; at most one
track change per 150 ms and a burst always ends on its last track; an unchanged, advanced timeline is not applied to a new track;
a Next/Previous command decides the slide direction for 3 s.

## Contract change
`IMediaService.Direction` (with a default implementation) and `NavigationDirection` were added to `MediaModel.cs`: the view cannot know the
direction otherwise. Existing implementers still compile.

## Test player for E2E
`Island.TestMediaPlayer.exe [--tracks N] [--rapid] [--gap] [--tone] [--length S] [--exit-after S]`
Prints `READY`, `TRACK n`, `STATE Playing|Paused`, `COMMAND Next|Previous|Play|Pause`, `SEEK s`; reads
`next|previous|play|pause|rapid|exit` from stdin. App id `Island.TestMediaPlayer`; titles are `Test Track n`.

## Sources consulted
- https://github.com/microsoft/Windows-classic-samples/tree/main/Samples/ApplicationLoopback (activation, flags, packet loop)
- https://github.com/MicrosoftDocs/sdk-api: `ActivateAudioInterfaceAsync`, `AUDIOCLIENT_ACTIVATION_PARAMS`,
  `AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS`, `IAudioClient::Initialize`, `ISystemMediaTransportControlsInterop`
- https://github.com/MicrosoftDocs/win32/blob/docs/desktop-src/CoreAudio/loopback-recording.md (event-driven loopback since 1703)
- https://github.com/microsoft/windows-rs `Win32/Media/Audio/mod.rs` (constant values)
- https://github.com/wine-mirror/wine/tree/master/include: `audioclient.idl`, `audiopolicy.idl`, `mmdeviceapi.idl` (IIDs, vtable order)
- https://github.com/MicrosoftDocs/winapps-winrt-api: `FlyoutBase.ShouldConstrainToRootBounds`
- https://forum.obsidian.md/t/windows-media-controls-show-obsidian-as-unknown-app/119966 (explicit app id is what sessions report)
- Windows SDK and Windows App SDK projection metadata in the NuGet packages (every API used compiles against it)
- OKLab constants: written from memory of https://bottosson.github.io/posts/oklab/, not re-fetched; tests check the results.

## Alternatives rejected
- Classic `[ComImport]`: its wrappers are bound to an apartment, and Core Audio objects without a proxy fail when a wrapper made on
  a pool thread is used on the UI thread. Generated wrappers call directly and can be released deterministically.
- Polling media state: not needed, the API raises events. NAudio: ruled out by the brief.
- Per-frame `CompositionTarget.Rendering`: forces XAML frames at the monitor rate. A 16 ms timer runs only while bars are visible.
- Progress by timer: the line is one linear compositor animation; only the digits tick, once a second, in the expanded view.

## Failure modes handled
Session disappears between calls (rebinds, 3 retries, then waits for the next session event); app restarts under the same id; calls
that hang (3 s limit; 5 s for artwork); damaged, huge (>8 MB or >40 MP) or missing artwork; late artwork; blank metadata; bogus
timelines and rates; unsupported commands (disabled); no audio device; default device change; device loss (reopen with back-off);
per-app loopback refused (falls back to system mix); player opens its audio stream late (second look after 1.5 s).

## Performance
Nothing was measured on Windows. By design: no timers or threads when nothing plays or the view is hidden; the capture thread sleeps
on events; the analyzer does not allocate per frame (tested); on a machine without audio the visualizer checks twice a second
while music plays and the view is visible.

## Security and privacy
- Strings from players are cleaned of control and bidi-override characters and limited to 300 characters. App ids are checked
  before use in a `shell:AppsFolder` path. Artwork is size-limited, decoded by Windows codecs, and kept in memory only.
- Audio samples stay in a 43 ms in-memory buffer and become band levels. They are never stored or sent. The system-mix fallback does
  include sound from other apps, and the tooltip says so. "Decorative" and "Off" never open an audio stream.
- Logs contain error types and the spectrum source, no titles or artists.

## How validated
- Linux: everything type-checks with warnings as errors; Core tests pass, including out-of-order artwork, bursts, gaps, stale timelines,
  hostile strings, NaN audio and palette legibility.
- **Not run on Windows by me.** `tests/Island.Windows.Tests/Media` is written for the CI runner: detection, metadata, artwork, palette,
  Next/Previous/Play/Pause/Seek reaching a separate process, bursts, gaps, a killed player, and the no-audio fallback.

## Remaining uncertainties
1. Whether media sessions work on the Windows Server runner. They need the "Now Playing Session Manager" service.
2. That the session reports the explicit app id `Island.TestMediaPlayer`. If not, the tests time out and print the ids that exist.
3. Process and system loopback with real sound: runners have no audio device. There, the volume test only checks the null path, and
   the tone test returns early with a note. Both need a manual run on a PC with speakers.
4. The look and motion of `MediaView`, the flyout inside the clipped window, and touch dragging have not been seen running.
5. Apps whose id does not resemble their executable cannot be matched: no volume slider, and system mix instead of per-app levels.
   The built-in Firefox id is that of the default install folder. Media Player's executable name is unverified, but packaged apps
   are matched by package id first.
6. Protected or exclusive-mode audio is silent in loopback; the bars then stay flat.
7. `MediaView` relies on the UI thread's `DispatcherQueueSynchronizationContext`, which `Application.Start` callers must install.
