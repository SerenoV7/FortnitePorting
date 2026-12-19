#!/usr/bin/env bash
# Checks every step between "FortnitePorting extracted the add-on" and "Blender listens on port 40000".
# Usage: linux/doctor.sh /path/to/blender
# Paste the whole output when asking for help. Close Blender and FortnitePorting's Blender export first.
set -uo pipefail

blender="${1:?usage: doctor.sh /path/to/blender}"
ok()   { printf '  [ ok ] %s\n' "$*"; }
bad()  { printf '  [FAIL] %s\n' "$*"; }
info() { printf '  [info] %s\n' "$*"; }

echo "1. Blender"
version_line="$("$blender" --version 2>/dev/null | head -n1)"
[[ -n "$version_line" ]] && ok "$version_line" || { bad "'$blender --version' printed nothing"; exit 1; }
ver="$(sed -E 's/^Blender ([0-9]+\.[0-9]+).*/\1/' <<<"$version_line")"

data="${FP_DATA:-${XDG_DATA_HOME:-$HOME/.local/share}/FortnitePorting}"
src="$data/Plugins/Blender/fortnite_porting"
dst="${XDG_CONFIG_HOME:-$HOME/.config}/blender/$ver/scripts/startup/fortnite_porting"

check_tree() {  # $1 = folder, $2 = label
    local dir="$1" label="$2"
    if [[ ! -d "$dir" ]]; then bad "$label folder missing: $dir"; return 1; fi
    ok "$label folder: $dir ($(find "$dir" -type f | wc -l) files)"
    local missing=0
    for f in __init__.py server.py ueformat/__init__.py data/fortnite_porting_data.blend; do
        [[ -f "$dir/$f" ]] || { bad "missing $f"; missing=1; }
    done
    return $missing
}

echo "2. Files FortnitePorting extracts (Plugins/Blender)"
if [[ -d "$data/Plugins" ]]; then
    stray="$(find "$data/Plugins" -name '*\\*' 2>/dev/null | head -n3)"
    if [[ -n "$stray" ]]; then bad "files with a backslash in their name (Windows path leaked into resource names):"; echo "$stray" | sed 's/^/         /'; fi
fi
check_tree "$src" "extracted" || info "if this folder is missing or incomplete, the problem is extraction, not Blender"

echo "3. Files installed into Blender ($ver)"
check_tree "$dst" "installed" || info "if only this one is missing, the problem is the copy step"
meta="$dst/fortnite_porting_meta.json"
[[ -f "$meta" ]] && ok "meta: $(tr -d '\n' < "$meta")" || bad "no fortnite_porting_meta.json (FortnitePorting never finished installing)"

echo "4. Python modules the add-on imports"
out="$("$blender" -b --factory-startup --python-expr "import zstandard, numpy; print('DEPS_OK')" 2>&1)"
if grep -q DEPS_OK <<<"$out"; then ok "zstandard and numpy import inside Blender"; else bad "import failed:"; tail -n5 <<<"$out" | sed 's/^/         /'; fi

echo "5. Does Blender start the server?"
if (exec 3<>/dev/tcp/127.0.0.1/40000) 2>/dev/null; then
    bad "port 40000 is already in use (another Blender open?). Close it and run again."; exit 1
fi
log="$(mktemp)"
"$blender" -b --python-expr "import time; time.sleep(12)" >"$log" 2>&1 &
pid=$!
listening=0
for _ in $(seq 1 20); do
    sleep 0.5
    if (exec 3<>/dev/tcp/127.0.0.1/40000) 2>/dev/null; then listening=1; break; fi
done
kill "$pid" 2>/dev/null; wait "$pid" 2>/dev/null
if [[ $listening -eq 1 ]]; then
    ok "something listens on 127.0.0.1:40000 while Blender runs: the add-on loads"
else
    bad "nothing listened on port 40000. Blender output (add-on errors show up here):"
    grep -v '^$' "$log" | tail -n 25 | sed 's/^/         /'
fi
rm -f "$log"
