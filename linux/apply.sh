#!/usr/bin/env bash
# Applies (or with --revert, removes) every patch in linux/patches. Safe to run repeatedly.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

patches=(linux/patches/*.patch)

if [[ "${1:-}" == "--revert" ]]; then
    for ((i=${#patches[@]}-1; i>=0; i--)); do
        p="${patches[$i]}"
        if git apply --reverse --check "$p" >/dev/null 2>&1; then
            git apply --reverse "$p"; echo "reverted:        $p"
        else
            echo "not applied:     $p"
        fi
    done
    exit 0
fi

failed=0
for p in "${patches[@]}"; do
    if git apply --reverse --check "$p" >/dev/null 2>&1; then
        echo "already applied: $p"
    elif git apply --check "$p" >/dev/null 2>&1; then
        git apply "$p"; echo "applied:         $p"
    else
        echo "FAILED:          $p" >&2
        git apply --check "$p" >&2 || true
        failed=1
    fi
done

if [[ $failed -ne 0 ]]; then
    echo >&2
    echo "Upstream changed lines a patch touches. See linux/README.md, 'When a patch no longer applies'." >&2
    exit 1
fi
