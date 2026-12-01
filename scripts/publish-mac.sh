#!/usr/bin/env bash
# Paquet macOS (à lancer sur le Mac, Apple Silicon) :
#   dist/Polyglotte.app              paquet d'appli signé ad hoc (runtime renforcé), pour que macOS attribue les
#                                    demandes d'autorisation (micro, capture audio) à Polyglotte et non au Terminal
#   dist/Polyglotte-macos-arm64.zip  le paquet zippé avec ditto (attributs et signature conservés)
# Contenu : Contents/MacOS (hôte « Polyglotte » + sortie de dotnet publish auto-contenue), Contents/Frameworks
# (libPolyglotteAudioMac.dylib, trouvée par PaLibrary via ../Frameworks), Contents/Resources/Polyglotte.icns
# (depuis assets/polyglotte.svg), Contents/Info.plist (version : Directory.Build.props).
# Option : --no-hardened-runtime (signe sans runtime renforcé, si l'appli ne démarre pas avec).
# dotnet : $DOTNET, sinon ~/.dotnet/dotnet, /opt/homebrew/bin/dotnet, /usr/local/share/dotnet/dotnet, puis le PATH.
set -euo pipefail

hardened=1
while [ $# -gt 0 ]; do
  case "$1" in
    --no-hardened-runtime) hardened=0; shift ;;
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
for tool in swift sips iconutil codesign ditto; do
  command -v "$tool" >/dev/null 2>&1 || { echo "$tool introuvable : installe Xcode ou les Command Line Tools (xcode-select --install)." >&2; exit 1; }
done

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props" | head -n1)"
[ -n "$version" ] || { echo "Version introuvable dans Directory.Build.props" >&2; exit 1; }

dist="$root/dist"
publish="$dist/osx-arm64"
app="$dist/Polyglotte.app"
zip="$dist/Polyglotte-macos-arm64.zip"
rm -rf "$publish" "$app" "$zip"
mkdir -p "$dist"

echo "== Bibliothèque native (Swift, release)"
(cd "$root/native/macos/PolyglotteAudioMac" && swift build -c release)
dylib="$root/native/macos/PolyglotteAudioMac/.build/release/libPolyglotteAudioMac.dylib"
[ -f "$dylib" ] || { echo "Dylib introuvable : $dylib" >&2; exit 1; }

echo "== Publication osx-arm64 (Polyglotte $version)"
"$dotnet" publish "$root/src/Polyglotte.App/Polyglotte.App.csproj" -c Release -r osx-arm64 --self-contained \
  -p:UseAppHost=true -p:DebugType=none -o "$publish"
[ -x "$publish/Polyglotte" ] || { echo "Hôte Polyglotte absent de $publish" >&2; exit 1; }

echo "== Assemblage de Polyglotte.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Frameworks" "$app/Contents/Resources"
cp -R "$publish/." "$app/Contents/MacOS/"
# La dylib va dans Frameworks (pas de copie à côté de l'hôte : PaLibrary la cherche ensuite dans ../Frameworks).
rm -f "$app/Contents/MacOS/libPolyglotteAudioMac.dylib"
cp "$dylib" "$app/Contents/Frameworks/"

# Icône : rendu du SVG à 824 px centré sur 1 024 (grille des icônes macOS), puis toutes les tailles de l'iconset.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
sips -s format png "$root/assets/polyglotte.svg" --resampleWidth 824 --out "$work/icon-824.png" >/dev/null
sips -p 1024 1024 "$work/icon-824.png" --out "$work/icon-1024.png" >/dev/null
iconset="$work/Polyglotte.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  sips -z "$size" "$size" "$work/icon-1024.png" --out "$iconset/icon_${size}x${size}.png" >/dev/null
  double=$((size * 2))
  sips -z "$double" "$double" "$work/icon-1024.png" --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/Polyglotte.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key>
  <string>com.sorokdva.polyglotte</string>
  <key>CFBundleName</key>
  <string>Polyglotte</string>
  <key>CFBundleDisplayName</key>
  <string>Polyglotte</string>
  <key>CFBundleExecutable</key>
  <string>Polyglotte</string>
  <key>CFBundleIconFile</key>
  <string>Polyglotte</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleShortVersionString</key>
  <string>$version</string>
  <key>CFBundleVersion</key>
  <string>$version</string>
  <key>LSMinimumSystemVersion</key>
  <string>14.2</string>
  <key>LSApplicationCategoryType</key>
  <string>public.app-category.utilities</string>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>NSMicrophoneUsageDescription</key>
  <string>Polyglotte translates your voice in real time.</string>
  <key>NSAudioCaptureUsageDescription</key>
  <string>Polyglotte captures Discord's audio to translate your teammates.</string>
</dict>
</plist>
PLIST
plutil -lint "$app/Contents/Info.plist" >/dev/null
printf 'APPL????' > "$app/Contents/PkgInfo"

echo "== Signature ad hoc"
xattr -cr "$app"
options=()
[ "$hardened" = 1 ] && options=(--options runtime)
# Code imbriqué d'abord, puis l'hôte avec ses droits, puis le paquet (sans --deep : tout est déjà signé).
# Contents/MacOS est un emplacement de code : chaque fichier y est signé, Mach-O (dylibs, createdump) ou non (dll,
# json : signature rangée dans ses attributs étendus, que ditto conserve). Le runtime renforcé ne concerne que Mach-O.
entitlements="$root/packaging/macos/Polyglotte.entitlements"
main="$app/Contents/MacOS/Polyglotte"
while IFS= read -r -d '' f; do
  [ "$f" = "$main" ] && continue
  case "$(file -b "$f")" in
    *Mach-O*) codesign --force --sign - ${options[@]+"${options[@]}"} "$f" ;;
    *) codesign --force --sign - "$f" ;;
  esac
done < <(find "$app/Contents/MacOS" "$app/Contents/Frameworks" -type f -print0)
codesign --force --sign - ${options[@]+"${options[@]}"} --entitlements "$entitlements" "$main"
codesign --force --sign - ${options[@]+"${options[@]}"} --entitlements "$entitlements" "$app"
codesign --verify --deep --strict "$app"
echo "Signature vérifiée (codesign --verify --deep --strict)."

echo "== Archive"
ditto -c -k --keepParent "$app" "$zip"
rm -rf "$publish"
echo "Paquet  : $app ($(du -sh "$app" | cut -f1))"
echo "Archive : $zip ($(stat -f %z "$zip") octets)"
echo "Contrôle : \"$app/Contents/MacOS/Polyglotte\" --version"
