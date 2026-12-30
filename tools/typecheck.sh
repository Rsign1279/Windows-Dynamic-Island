#!/usr/bin/env bash
# Type-checks every project on any OS and runs the platform-neutral tests.
# A runnable Windows build needs Windows (see README, "Building").
set -euo pipefail
cd "$(dirname "$0")/.."
q=(-v q --nologo -clp:NoSummary)
dotnet build src/Island.Hook "${q[@]}" -p:PublishAot=false
dotnet build tests/Island.Windows.Tests "${q[@]}"
dotnet build src/Island.App "${q[@]}" -t:Restore -p:Platform=x64
dotnet build src/Island.App "${q[@]}" -t:Compile -p:Platform=x64 --no-restore
[ "${1:-}" = "--no-test" ] || dotnet test tests/Island.Core.Tests --nologo -v q
echo "typecheck ok"
