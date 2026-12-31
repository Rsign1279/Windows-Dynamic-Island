#!/usr/bin/env bash
# Fails when a direct or transitive package has a known advisory. `dotnet list` itself always exits 0.
# Usage: build/audit.sh [project or solution]   (restore first)
set -euo pipefail
report=$(dotnet list "${1:-$(dirname "$0")/../Island.slnx}" package --vulnerable --include-transitive --format json)
jq -e '(.projects | length > 0) and ((.problems // []) | length == 0)' <<<"$report" >/dev/null || { echo "$report"; echo "::error::The dependency audit did not complete"; exit 1; }
found=$(jq -r '[.projects[].frameworks[]? | (.topLevelPackages[]?, .transitivePackages[]?) | select((.vulnerabilities // []) | length > 0)]
  | unique_by(.id, .resolvedVersion)[] | "\(.id) \(.resolvedVersion): " + ([.vulnerabilities[] | "\(.severity) \(.advisoryurl)"] | join(", "))' <<<"$report")
[ -z "$found" ] && { echo "No known vulnerable packages."; exit 0; }
while IFS= read -r line; do echo "::error title=Vulnerable package::$line"; done <<<"$found"
exit 1
