# Building ISLAND

## Requirements

- Windows 11 (build 22000 or later) to build, run and package. Linux and macOS can type-check everything and run the Core tests.
- A .NET SDK of the feature band in `global.json` (10.0.1xx, that patch or later). It decides which .NET runtime ships
  inside the app.
- For `build/publish.ps1`: PowerShell 7, and Visual Studio or its Build Tools with "Desktop development with C++" for the
  architecture you build, because `island-hook.exe` is compiled to native code.
- For the installer: [Inno Setup](https://jrsoftware.org/isinfo.php) 6.3 or later.

## Everyday commands

| | |
|---|---|
| Build and test on Windows | `dotnet test Island.slnx -p:Platform=x64` (or `ARM64`) |
| Run | `dotnet run --project src/Island.App -p:Platform=x64` |
| Check on Linux or macOS | `tools/typecheck.sh` |
| Audit dependencies | `dotnet restore Island.slnx`, then `build/audit.sh` |

Package versions are in `Directory.Packages.props`, and `packages.lock.json` files record what may be restored. CI refuses
anything else, so commit the lock files that a restore changes after you update a package or the SDK.

## Packages

```powershell
build/publish.ps1 -Platform x64     # artifacts/publish/x64: self-contained folder with Island.exe and island-hook.exe
build/package.ps1 -Platform x64     # artifacts/package: portable zip and setup
```

`installer/test.ps1` installs, launches, upgrades and uninstalls a setup. Use a disposable machine: it replaces an existing
installation. Silent installation takes the usual Inno Setup switches; `/TASKS=startup` turns on start at sign-in:

```powershell
ISLAND-0.1.0-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /TASKS=startup
```

The installer relies on the app for this: a running instance exits on `Island.exe --quit`, `Island.exe --uninstall-integrations`
removes ISLAND's hooks from other tools, `Island.exe --delete-data` deletes the data folder and the saved keys (both exit with 0
on success), and start at sign-in is the value `ISLAND` under
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. A silent uninstall keeps `%LOCALAPPDATA%\Island`; otherwise it asks.

## Releasing

1. Set `<Version>` in `Directory.Build.props` and `src/Island.App/app.manifest`, and complete that version's section in `CHANGELOG.md`.
2. Optionally rehearse: run the **Release** workflow by hand. It does everything except the attestation and the release.
3. Push the tag, for example `git tag v0.1.0 && git push origin v0.1.0`. A tag that does not match the version fails.
   Or, on GitHub: *Releases > Draft a new release*, create that tag on `main`, leave the text empty and publish. The workflow then
   adds the files and the text to that release, in about 10 minutes.

The workflow runs all of CI for both architectures on native runners, then publishes the packages with `SHA256SUMS` and a
[build provenance attestation](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations).
A version with a suffix, such as `0.2.0-beta.1`, becomes a pre-release.

## Signing

Releases are unsigned until a certificate is configured, and the release notes say so. To sign, add two repository secrets:

| Secret | Value |
|---|---|
| `SIGNING_CERTIFICATE` | Base64 of a code signing `.pfx`: `[Convert]::ToBase64String([IO.File]::ReadAllBytes('cert.pfx'))` |
| `SIGNING_CERTIFICATE_PASSWORD` | Its password |

`build/sign.ps1` then signs and timestamps the unsigned programs and libraries, the setup and the uninstaller. Only the Release
workflow receives the secrets. Certificate authorities now issue publicly trusted keys on hardware or in cloud services, which
cannot be exported to a `.pfx`; with one of those, replace the body of `build/sign.ps1` with the vendor's signing command.
