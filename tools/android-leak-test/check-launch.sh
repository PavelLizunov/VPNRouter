#!/usr/bin/env bash
set -euo pipefail

package=com.ninitux.vpnrouter
test "$(adb shell getprop ro.build.version.sdk | tr -d '\r')" = 23
adb install -g "$1"
adb shell am force-stop "$package"
adb shell am start -W -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p "$package" |
    tr -d '\r' | grep -Fx 'Status: ok'

# A successful intent can still be followed by a crash or an error dialog.
for attempt in {1..30}; do
    focus=$(adb shell dumpsys window windows | grep -F 'mCurrentFocus=' || true)
    if [[ "$focus" == *" $package/"* ]]; then
        sleep 5
        adb shell dumpsys window windows | grep -F 'mCurrentFocus=' | grep -F " $package/"
        exit 0
    fi
    sleep 1
done
echo 'VPNRouter did not take focus on Android 6.' >&2
exit 1
