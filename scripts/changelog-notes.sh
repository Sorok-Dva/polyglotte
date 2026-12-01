#!/usr/bin/env bash
# Prints the body of one version's section of CHANGELOG.md (used as GitHub release notes).
#   scripts/changelog-notes.sh 0.1.0        (a leading "v" is accepted: v0.1.0)
#   scripts/changelog-notes.sh 0.1.0 path/to/CHANGELOG.md
# Fails if the section is missing or empty.
set -euo pipefail

[ $# -ge 1 ] || { echo "usage: $0 <version> [CHANGELOG.md]" >&2; exit 2; }
version="${1#v}"
file="${2:-$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/CHANGELOG.md}"
[ -f "$file" ] || { echo "$file not found" >&2; exit 1; }

notes="$(awk -v v="$version" '
  /^## \[/ { if (found) exit; if (index($0, "## [" v "]") == 1) { found = 1; next } }
  found && /^\[[^]]+\]: / { exit }
  found { print }
' "$file" | sed -e '/./,$!d' | sed -e ':a' -e '/^\n*$/{$d;N;ba' -e '}')"

[ -n "$notes" ] || { echo "No CHANGELOG.md section for version $version" >&2; exit 1; }
printf '%s\n' "$notes"
