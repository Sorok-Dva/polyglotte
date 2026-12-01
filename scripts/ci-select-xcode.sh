#!/usr/bin/env bash
# CI (GitHub macOS runners): selects the newest stable Xcode 16 or later, so that Swift 6 is available.
set -euo pipefail

xcode="$(ls -d /Applications/Xcode_*.app 2>/dev/null \
  | grep -viE 'beta|_rc|release.candidate' \
  | awk -F'Xcode_' '{ v = $2; sub(/\.app$/, "", v); split(v, p, "."); if (p[1] + 0 >= 16) print }' \
  | sort -V | tail -n 1 || true)"
[ -n "$xcode" ] || { echo "No Xcode 16 or later found in /Applications" >&2; ls -d /Applications/Xcode*.app >&2 || true; exit 1; }
echo "Using $xcode"
sudo xcode-select -s "$xcode"
xcodebuild -version
swift --version
