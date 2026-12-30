# Windows Integration review: clipboard, file shelf, launcher, storage

## Proposed solution
- **Policy in Core, platform behind small interfaces.** `ClipboardService`, `ShelfService` and `LauncherService` are in Island.Core and
  are unit-tested here. Windows supplies `IClipboardMonitor`, `IDataProtector`, `IFileShell` and `IAppShell`.
- **Storage.** `IslandDatabase`: WAL, one pooled connection per operation, migrations by `user_version` inside a write transaction. A
  corrupt or newer-schema file is renamed to `island.db.unusable` (one copy kept) and a new one is created.
- **Clipboard.** Message-only window with `AddClipboardFormatListener` on its own thread: `GetClipboardData` can block while the source
  app renders, so it must not run on the UI thread. Files, then text, then PNG or DIB (stored as PNG). 80 ms settle time coalesces bursts.
  Own writes are recognized by clipboard owner. Retention also runs hourly, so it holds when nothing is copied.
- **Shelf.** References only, at most 100. Probes run on dedicated threads with a 2 s timeout; one timeout skips the rest of that share.
- **Launcher.** `shell:AppsFolder` supplies apps, AppUserModelIDs and icons. Ranking is tiered (exact, prefix, word, initials, substring,
  subsequence); usage only reorders within a tier. Recents are launches made from Island, nothing else.
- **Views.** Code-only, virtualized ListView/GridView, keyboard and context-menu access to every action.

### Composition
```csharp
var db = new IslandDatabase(paths, log);
var monitor = new ClipboardMonitor(log);
var clipboard = new ClipboardService(new ClipboardStore(db, new DpapiProtector(), log), monitor, settings, log);
var shelf = new ShelfService(new FileShell(log), settings, db, log);
var launcher = new LauncherService(new AppShell(log), settings, new LaunchHistory(db, log), log);
// Dispose services first, then monitor, then db.
```

### Contract change
`IShelfService` gained `CanRunCode`, `OpenAsync`, `RevealAsync` and `GetImageAsync`. Views only see interfaces, so there was no other way
to reach the shell. `AppServices` is unchanged.

## Feasibility
Everything uses documented Win32 or shell APIs. No new NuGet packages.

## Sources
From `raw.githubusercontent.com/MicrosoftDocs/sdk-api` and `.../win32`: AddClipboardFormatListener, clipboard-formats (history and cloud
opt-outs), SHOpenFolderAndSelectItems, SHELLEXECUTEINFOW, AssocIsDangerous, IShellItemImageFactory::GetImage. Style resource names come from
`generic.xaml` in the Microsoft.WindowsAppSDK.WinUI 2.7.2 package.

## Alternatives rejected
- **SQL LIKE search:** payloads are encrypted, so SQL cannot see them. Search is a literal in-memory match, so `%` and `_` need no escaping.
- **Plain content hash for dedupe:** a hash of a short secret can be reversed by guessing. HMAC with a DPAPI-protected key is used.
- **WinRT `Clipboard`:** needs a UI thread and focus, and hides the owner process.
- **IApplicationActivationManager:** `ShellExecuteEx` on the AppsFolder item is one path for desktop and packaged apps.
- **System.Security.Cryptography.ProtectedData package:** two P/Invokes do the same.

## Failure modes
- Clipboard locked: about 0.5 s of retries, then five more attempts 0.5 s apart; then that change is dropped and logged.
- Items over the caps (1M characters, 24 MB PNG, 64 MP, 1000 files) are not recorded. The user is not told.
- Two different copies within 80 ms: only the last is recorded.
- DPAPI key lost: old items are hidden until retention removes them; new ones work.
- Database unavailable: the clipboard shows no history; the shelf and launcher work without persistence.
- A stuck thumbnail handler is abandoned after 5 s and a new thread takes over.

## Performance
Idle cost by design: one blocked thread, one hourly timer. STA threads end after 10 s idle. Total payload is capped at 16 MB of text (also in
memory) and 128 MB of images (disk only), excluding pinned items. Icon cache: 256 entries. **Nothing has been measured on Windows.**

## Security
- At rest: text, URLs, file lists and images are DPAPI-encrypted, `secure_delete` is on and the WAL is truncated after deletes. **Not
  encrypted:** kind, size, time, pin state, source exe name, image dimensions, shelf paths (only if persistence is on), launch history.
- DPAPI does not protect against software running as the same user.
- `ExcludeClipboardContentFromMonitorProcessing`, `Clipboard Viewer Ignore` and `CanIncludeInClipboardHistory=0` are honored before any content
  is read. `CanUploadToCloudClipboard=0` is ignored: it only limits syncing, which Island does not do.
- The secret detector is a heuristic. It misses short or word-based passwords and can skip harmless random-looking text.
- App exclusion uses the clipboard owner. A browser extension of a password manager appears as the browser, so it is not excluded by name.
- Launching passes no arguments. Apps must be in the current system list; custom targets are revalidated at launch (.exe, folder, http/https).
- Opening a shelf file that can run code asks first; focus starts on Cancel. Windows' own security prompts are not suppressed.
- Drag out offers copy and link, never move.

## How validated
- Run here (Linux): 164 Core tests for this area, including corruption, concurrency, dead shares, malformed bitmaps, tampered settings and a
  scan of the database files for plaintext. Everything compiles with warnings as errors.
- **Not run:** all tests in `tests/Island.Windows.Tests/{Clipboard,Shelf,Launcher}` and all three views. They need Windows.

## Remaining uncertainties (check on Windows first)
1. That the relative parsing name of AppsFolder children is the AppUserModelID for every entry. The launch test covers one app.
2. The launch test expects Notepad, Command Prompt, Calculator or Windows PowerShell under its English name.
3. Whether context menus open outside the clipped island window (`ShouldConstrainToRootBounds = false`), and drag out from tiles.
4. Look of the lists: selection and hover colors depend on overriding theme resources.
5. Paths longer than 260 characters may fail in the shell calls (open, reveal, thumbnail).
