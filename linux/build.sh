#!/usr/bin/env bash
# Applies the Linux patches and publishes a linux-x64 build into linux/out (override with OUT=...).
# Extra arguments are passed to `dotnet publish`.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$(dirname "$here")"

"$here/apply.sh"
git -C "$root" submodule update --init --recursive

dotnet publish "$root/src/FortnitePorting/FortnitePorting.csproj" \
    -c Release -r linux-x64 --self-contained true \
    -p:EmbedUpdater=false -p:PublishSingleFile=false \
    -o "${OUT:-$here/out}" "$@"
