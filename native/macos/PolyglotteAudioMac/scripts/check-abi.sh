#!/bin/bash
# Builds the release dylib, checks that its exported pa_* symbols are exactly the functions declared
# in include/polyglotte_audio.h, then compiles and runs scripts/abi_smoke.c against it.
# Harmless: opens no audio device, no tap, no keychain item, no hotkey.
set -euo pipefail
cd "$(dirname "$0")/.."

swift build -c release
BIN="$(swift build -c release --show-bin-path)"
DYLIB="$BIN/libPolyglotteAudioMac.dylib"
[ -f "$DYLIB" ] || { echo "missing $DYLIB" >&2; exit 1; }

exported="$(nm -gU "$DYLIB" | awk '{print $3}' | grep -E '^_pa_' | sed 's/^_//' | sort -u)"
declared="$(grep -oE '\bpa_[a-z_]+\(' include/polyglotte_audio.h | tr -d '(' | sort -u)"
if [ "$exported" != "$declared" ]; then
    echo "Exported symbols and header declarations differ:" >&2
    diff <(echo "$declared") <(echo "$exported") >&2 || true
    exit 1
fi
echo "exports match header: $(echo "$exported" | wc -l | tr -d ' ') functions"

clang -std=c11 -Wall -Wextra -Werror -I include scripts/abi_smoke.c \
    -L "$BIN" -lPolyglotteAudioMac -Wl,-rpath,"$BIN" -o "$BIN/abi-smoke"
"$BIN/abi-smoke"
echo "install name: $(otool -D "$DYLIB" | tail -n 1)"
echo "dylib: $DYLIB"
