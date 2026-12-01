#!/usr/bin/env bash
# Construit Polyglotte sur le Mac (à lancer sur le Mac, depuis n'importe où) :
#   1. la bibliothèque native libPolyglotteAudioMac.dylib (Swift, « swift build -c release ») ;
#   2. la solution .NET (la dylib est copiée à côté de Polyglotte.dll par Polyglotte.Platform.Mac.csproj) ;
#   3. vérifie que la dylib est bien dans le dossier de sortie de l'appli.
# Options : -c Release|Debug (défaut : Debug), --test (lance aussi « dotnet test »).
# dotnet : $DOTNET, sinon ~/.dotnet/dotnet, /opt/homebrew/bin/dotnet, /usr/local/share/dotnet/dotnet, puis le PATH.
set -euo pipefail

configuration=Debug
run_tests=0
while [ $# -gt 0 ]; do
  case "$1" in
    -c|--configuration)
      if [ $# -lt 2 ] || [ -z "$2" ] || [ "${2#-}" != "$2" ]; then
        echo "L'option $1 attend une valeur : Debug ou Release." >&2; exit 2
      fi
      configuration="$2"; shift 2 ;;
    --test) run_tests=1; shift ;;
    *) echo "Option inconnue : $1" >&2; exit 2 ;;
  esac
done

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet="${DOTNET:-}"
if [ -z "$dotnet" ]; then
  for candidate in "$HOME/.dotnet/dotnet" /opt/homebrew/bin/dotnet /usr/local/share/dotnet/dotnet "$(command -v dotnet || true)"; do
    if [ -n "$candidate" ] && [ -x "$candidate" ]; then dotnet="$candidate"; break; fi
  done
fi
if [ -z "$dotnet" ] || [ ! -x "$dotnet" ]; then
  echo "dotnet (SDK .NET 8) introuvable : installe-le (https://dot.net/v1/dotnet-install.sh --channel 8.0, dans ~/.dotnet)," >&2
  echo "ou indique son chemin : DOTNET=/chemin/vers/dotnet $0" >&2
  exit 1
fi
if ! command -v swift >/dev/null 2>&1; then
  echo "swift introuvable : installe Xcode ou les Command Line Tools (xcode-select --install)." >&2
  exit 1
fi

echo "== Bibliothèque native (Swift, release)"
(cd "$root/native/macos/PolyglotteAudioMac" && swift build -c release)
dylib="$root/native/macos/PolyglotteAudioMac/.build/release/libPolyglotteAudioMac.dylib"
[ -f "$dylib" ] || { echo "Dylib introuvable : $dylib" >&2; exit 1; }

echo "== Solution .NET ($configuration)"
"$dotnet" build "$root/Polyglotte.sln" -c "$configuration"

out="$root/src/Polyglotte.App/bin/$configuration/net8.0"
if [ ! -f "$out/libPolyglotteAudioMac.dylib" ]; then
  # Filet de sécurité (la copie est normalement faite par MSBuild).
  cp "$dylib" "$out/"
fi
echo "== Appli prête : $out"
echo "   Autotest : cd \"$out\" && \"$dotnet\" Polyglotte.dll --selftest"
echo "   Appli    : cd \"$out\" && \"$dotnet\" Polyglotte.dll"

if [ "$run_tests" = 1 ]; then
  echo "== Tests"
  "$dotnet" test "$root/Polyglotte.sln" -c "$configuration" --no-build
fi
