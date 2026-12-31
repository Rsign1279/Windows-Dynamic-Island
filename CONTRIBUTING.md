# Contributing

Thanks for helping. For anything larger than a fix, please open an issue first so the approach can be agreed.

1. Set up and build as described in [docs/BUILDING.md](docs/BUILDING.md).
2. Keep a pull request to one change. Put logic in `src/Island.Core` where it can be tested on any OS, and add a test that
   fails without your change. Behavior that only exists on Windows goes in `tests/Island.Windows.Tests`.
3. Run `tools/typecheck.sh` (Linux, macOS, Git Bash) or `dotnet test Island.slnx -p:Platform=x64` (Windows). Warnings are errors.
4. Describe a user-visible change under the newest version in `CHANGELOG.md`.

Ground rules for the code:

- No simulated data, placeholder features or integrations that do not work. If something is unsupported, the UI says so.
- Local first: no telemetry, and no new network destination without discussing it.
- Never log clipboard contents, credentials, prompts, commands or file contents.
- A new package needs a reason. Update `THIRD-PARTY-NOTICES.md` when a build starts to contain it.

Contributions are accepted under the [MIT License](LICENSE).

## Security

Please report vulnerabilities privately through the repository's **Security** tab ("Report a vulnerability"), not in an issue.

## Release

1. Set the version in `Directory.Build.props` and `src/Island.App/app.manifest`, and give `CHANGELOG.md` a section for it. Wait until `main` is green.
2. On GitHub, open *Releases > Draft a new release*, create the tag `v<version>` on `main` and publish. Leave the text empty. Pushing the tag does the same.
3. The release workflow builds and tests that commit, then adds the installers, portable zips, checksums and text to the release. This takes about 10 minutes.

To rehearse, run the *Release* workflow by hand. It does everything except publish.
