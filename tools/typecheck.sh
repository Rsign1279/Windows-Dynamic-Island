#!/usr/bin/env bash
# Type-checks every project on any OS and runs the platform-neutral tests.
# A runnable Windows build needs Windows (see README, "Building").
set -euo pipefail
cd "$(dirname "$0")/.."
q=(-v q --nologo -clp:NoSummary)
dotnet build src/Island.Hook "${q[@]}"
dotnet build tests/Island.Windows.Tests "${q[@]}"
# mt.exe, which merges the app manifest, is a Windows binary. Compiling only needs its output to exist.
manifests=src/Island.App/obj/x64/Debug/net10.0-windows10.0.26100.0/win-x64/Manifests
mkdir -p "$(dirname "$manifests")/generated" "$manifests" && touch "$manifests/app.manifest"
dotnet build src/Island.App "${q[@]}" -t:Restore -p:Platform=x64
dotnet build src/Island.App "${q[@]}" -t:Compile -p:Platform=x64 -p:ManifestTool=/bin/true --no-restore
[ "${1:-}" = "--no-test" ] || dotnet test tests/Island.Core.Tests --nologo -v q
echo "typecheck ok"
