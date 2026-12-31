#!/usr/bin/env bash
# Run in a disposable hosted job with the system HarfBuzz already loaded.
set -euo pipefail
test "${RUNNER_ENVIRONMENT:-}" = github-hosted
app=$(realpath "$1")
test -x "$app"
home=$(mktemp -d)
trap 'rm -rf -- "$home"' EXIT
cat > "$home/fonts.conf" <<XML
<?xml version="1.0"?>
<fontconfig>
  <dir>/usr/share/fonts</dir>
  <cachedir>$home/font-cache</cachedir>
</fontconfig>
XML
test ! -e "$home/font-cache"
export HOME="$home" XDG_CONFIG_HOME="$home/.config" XDG_DATA_HOME="$home/.local/share"
export XDG_RUNTIME_DIR="$home" XDG_CACHE_HOME="$home/.cache" FONTCONFIG_FILE="$home/fonts.conf"
timeout 70 xvfb-run -a -s '-screen 0 1280x800x24' bash -eu -c '
    LD_PRELOAD=libharfbuzz.so.0 LD_DEBUG=bindings LD_DEBUG_OUTPUT="$HOME/bindings" "$1" &
    pid=$!
    trap "kill $pid 2>/dev/null || true; wait $pid || true" EXIT
    timeout 45 xdotool search --sync --onlyvisible --name "^VPNRouter" >/dev/null
    sleep 3
    kill -0 "$pid"
    xdotool search --onlyvisible --name "^VPNRouter" >/dev/null
    test -s "$HOME/bindings.$pid"
    grep -q "libharfbuzz.so.0" "$HOME/bindings.$pid"
    grep -Eq "binding file .*libHarfBuzzSharp.so .* to .*libHarfBuzzSharp.so .*hb_shape_plan_create_cached2" "$HOME/bindings.$pid"
' check-font-startup "$app"
echo "The desktop started with a cold font cache and the bundled shape plan implementation."
