#!/usr/bin/env bash
# Usage: build-appimage.sh <publish-dir> <output.AppImage>
# Wraps a linux-x64 publish folder into an AppImage. Set APPIMAGETOOL to use a local appimagetool.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(dirname "$(dirname "$here")")"

publish="${1:?usage: build-appimage.sh <publish-dir> <output.AppImage>}"
output="${2:?usage: build-appimage.sh <publish-dir> <output.AppImage>}"

[[ -x "$publish/FortnitePorting" ]] || { echo "No FortnitePorting executable in $publish" >&2; exit 1; }

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

appdir="$work/FortnitePorting.AppDir"
mkdir -p "$appdir/usr/lib/fortniteporting"
cp -a "$publish/." "$appdir/usr/lib/fortniteporting/"

install -m755 "$here/AppRun" "$appdir/AppRun"
install -m644 "$here/fortniteporting.desktop" "$appdir/fortniteporting.desktop"
cp "$root/src/FortnitePorting/Assets/LogoRebrand.png" "$appdir/fortniteporting.png"
ln -s fortniteporting.png "$appdir/.DirIcon"

tool="${APPIMAGETOOL:-}"
if [[ -z "$tool" ]]; then
    tool="$work/appimagetool"
    curl -fsSL -o "$tool" "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage"
    chmod +x "$tool"
fi

mkdir -p "$(dirname "$output")"
# --appimage-extract-and-run: CI runners have no FUSE
ARCH=x86_64 "$tool" --appimage-extract-and-run "$appdir" "$output"
echo "Built $output"
