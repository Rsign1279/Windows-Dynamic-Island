#!/usr/bin/env bash
# Prints the release notes: the version's section of CHANGELOG.md plus how to install and verify.
# Usage: build/release-notes.sh <version> [signed: true|false]
set -euo pipefail
version=$1 signed=${2:-false}
changes=$(awk -v heading="## [$version]" 'index($0, "## [") == 1 { on = index($0, heading) == 1; next } on && !/^\[.*\]: / { print }' "$(dirname "$0")/../CHANGELOG.md")
[ -n "${changes//[[:space:]]/}" ] || { echo "::error::CHANGELOG.md has no section for $version" >&2; exit 1; }
echo "$changes"
cat <<NOTES

## Install

Windows 11, x64 or ARM64. Pick the file for your processor:

- \`ISLAND-$version-<arch>-setup.exe\` installs for the current user and needs no administrator rights.
- \`ISLAND-$version-<arch>-portable.zip\` runs from any folder: unpack it and start \`Island.exe\`.

NOTES
if [ "$signed" = true ]; then
  echo "The programs and installers carry an Authenticode signature."
else
  echo "**These builds are not code-signed.** Windows SmartScreen will warn about an unknown publisher; \"More info\" then \"Run anyway\" continues."
fi
cat <<NOTES

Check a download against \`SHA256SUMS\`, and check that this repository's workflow built it:

\`\`\`
gh attestation verify ISLAND-$version-x64-setup.exe --repo ${GITHUB_REPOSITORY:-Rsign1279/Windows-Dynamic-Island}
\`\`\`

By installing you accept the MIT License and the Microsoft Windows App SDK license terms, both included in the download.
NOTES
