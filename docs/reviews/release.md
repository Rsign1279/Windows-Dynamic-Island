# Release engineering review

## Solution

- `ci.yml`: Linux job (locked restore, Core tests, dependency audit) and native x64 and ARM64 Windows jobs (locked restore, build with
  warnings as errors, all tests, publish, package, `tests/e2e/run.ps1` once it exists, silent install/upgrade/uninstall test).
- `release.yml`: a `v*` tag must match `Directory.Build.props` and have a changelog section. Reuses `ci.yml`, then checksums, provenance
  attestation and GitHub release. Started by hand it is a rehearsal without the last two.
- `codeql.yml` (C# and workflows) and Dependabot (NuGet, .NET SDK, actions). Actions are pinned by commit, tokens are read-only except
  in the publish and CodeQL jobs.
- `build/publish.ps1` -> `build/package.ps1` -> `installer/island.iss` (Inno Setup, per user), checked by `installer/test.ps1`.

## Findings that changed the build

1. **`dotnet publish` produced an app that crashes at start** (0xC000027B): it leaves out the app's `.pri`, without which
   `XamlControlsResources` cannot load. `dotnet build` output is fine, so the spike did not show it. Fixed with `EnableMsixTooling`.
2. **Component packages instead of the Windows App SDK metapackage** drop AI, ML, Search, Widgets, DWrite and Runtime. No WinUI library
   mentions DWriteCore. The spike app renders the same with it.
3. **SDK build tool packages were in the lock files** (ILLink, ILCompiler). Their hashes differ between Microsoft's and the distribution-built
   SDK here, so locked restore failed on the runners. Core and Hook no longer have a lock file; everything that ships is still locked in Island.App.

## Size and startup

Measured with the spike app (WinUI window, control styles, TextBox) on GitHub runners: folder / zip, process start to window shown
(median of warm runs 2 to 4), private memory. The first run of each took 0.2 to 0.9 s. Rows a and b are from different runs of the
runners, so compare startup within a run only.

| Variant | x64 | ARM64 |
|---|---|---|
| a. Metapackage | 234 / 93 MB, 239 ms, 29 MB | 252 / 91 MB, 277 ms, 30 MB |
| a. Components | 171 / 68 MB, 232 ms, 29 MB | 188 / 66 MB, 288 ms, 30 MB |
| a. + ReadyToRun | 215 / 81 MB, 156 ms, 34 MB | 242 / 77 MB, 198 ms, 35 MB |
| b. + ReadyToRun | 215 / 81 MB, 196 ms, 33 MB | 242 / 77 MB, 191 ms, 35 MB |
| b. **+ ReadyToRun except the WinRT projection (chosen)** | 184 / 72 MB, 210 ms, 29 MB | 204 / 69 MB, 221 ms, 30 MB |
| b. + trimming (`TrimMode=partial`) | 87 / 36 MB, 187 ms, 26 MB | 98 / 35 MB, 190 ms, 27 MB |

ISLAND itself, still with an empty `Main`: setup 48 MB (x64) and 46 MB (ARM64), portable zip 73 and 71 MB, installed 188 and 208 MB.

**Trimming is off** because it is unproven for the real app. It crashed the spike until the one class deriving from a WinUI type was made
`partial`; then it worked. To adopt it: every class that derives from a WinUI/WinRT type must be `partial`, no reflection-based
JSON, no `[ComImport]` interop, and the end-to-end test must pass on the trimmed build. It would halve the installed size.

## Alternatives rejected

MSIX (an unsigned package cannot be installed normally, and it complicates hooks that call an exe by path); WiX (more work for a per-user
install); single file (extracts itself to a temp folder); framework-dependent (needs two runtime installs first).

## Security

Per-user install without elevation. Signing is optional and only the Release workflow gets the secrets; the certificate is loaded in
memory, never written or passed on a command line. Without it releases are unsigned, SmartScreen warns, and the notes say so.
Inno Setup, the C++ tools and `gh` come from the runner image and are not pinned.

## Licensing

MIT works for ISLAND's source. The Windows App SDK files that its packages place next to the app may be redistributed (section 3a), but
end users must accept its terms (3b), so the setup shows them and both packages include them. SQLitePCLRaw is Apache-2.0, SQLite public
domain, .NET and Microsoft.Data.Sqlite MIT.

## Validated on real runners (windows-2025 x64 and windows-11-arm)

- CI green on both. Install, file integrity, Start menu, sign-in entry, registration, upgrade, uninstall and kept user data: checked in CI.
- Closing a running instance, reopening it after a silent upgrade, and signing the binaries and setup (with a throwaway certificate) were
  checked with a **stand-in** program that honors the contract, not with ISLAND, whose `Main` was empty.
- Release rehearsal and CodeQL workflows ran green on this branch. The audit was seen failing on a package with a known advisory.

## Not verified

- The attestation and `gh release create` steps: they only run on a tag.
- ISLAND's own launch, `--quit` and `--uninstall-integrations`. CI requires them as soon as `tests/e2e/run.ps1` exists.
- Interactive wizard pages, the "delete user data" question, non-English Windows, a standard (non-administrator) account, a trusted certificate.
- Redistribution terms of `Microsoft.Windows.SDK.NET.dll`. The .NET SDK adds it to every app that targets Windows, but the Windows SDK's
  list of redistributable files could not be opened from here.
- CodeQL alerts: the workflow passes, but this environment's token may not read the results.

## Sources

Package contents, targets and license files of Microsoft.WindowsAppSDK.* 2.7.2, Microsoft.Windows.SDK.BuildTools.MSIX, WebView2 and
SQLitePCLRaw 2.1.14; github.com/actions/runner-images and partner-runner-images (installed tools);
raw.githubusercontent.com: ericsink/SQLitePCL.raw, microsoft/CsWinRT, dotnet/runtime licenses; tags of the pinned actions.
