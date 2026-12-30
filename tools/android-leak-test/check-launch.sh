#!/usr/bin/env bash
set -euo pipefail

package=com.ninitux.vpnrouter
test "$(adb shell getprop ro.build.version.sdk | tr -d '\r')" = 23
# .NET generates the Java class name. Read it from this APK instead of
# relying on implicit intent resolution in the old activity manager.
aapt=$(find "${ANDROID_HOME:?}/build-tools" -name aapt -type f | sort -V | tail -1)
activity=$("$aapt" dump badging "$1" | sed -n "s/^launchable-activity: name='\([^']*\)'.*/\1/p")
[[ "$activity" =~ ^[A-Za-z0-9_.]+$ ]] || { echo 'Missing or ambiguous APK launcher.' >&2; exit 1; }
diagnose() {
    echo "Android 6 launch failed during $stage." >&2
    # Only print exception types and frames from the empty CI emulator.
    adb logcat -b all -d -v brief AndroidRuntime:E mono-rt:E DEBUG:E art:E libc:F '*:S' |
        grep -Eo '([[:alnum:]_$.]+(Exception|Error)|Fatal signal [0-9]+|at [[:alnum:]_$.]+\(|[[:alnum:]_.-]+\.so)' |
        head -40 >&2 || true
}
stage="waiting for the Android package manager"
trap diagnose ERR
adb logcat -c
for attempt in {1..30}; do
    framework=$(adb shell pm path android | tr -d '\r' || true)
    if [[ "$framework" == package:/* ]]; then
        break
    fi
    sleep 2
done
[[ "$framework" == package:/* ]]

# Old adb can exit zero even when the remote package manager aborts.
stage="installing the APK"
install_result=$(adb install -r "$1" 2>&1 | tr -d '\r')
printf '%s\n' "$install_result"
grep -Eq '^Success[[:space:]]*$' <<< "$install_result"
stage="checking the installed package"
adb shell pm path "$package" | tr -d '\r' | grep -E '^package:/data/app/.+\.apk$'

stage="starting $activity"
adb shell am force-stop "$package"
result=$(timeout 60 adb shell am start -W -n "$package/$activity" | tr -d '\r')
printf '%s\n' "$result" | grep -E '^(Starting:|Status:|Activity:|Error|Warning|WaitTime:)' || true
grep -Eq '^Status:[[:space:]]+ok[[:space:]]*$' <<< "$result"

# A successful intent can still be followed by a crash or an error dialog.
stage="waiting for the app window"
for attempt in {1..30}; do
    focus=$(adb shell dumpsys window windows | grep -F 'mCurrentFocus=' || true)
    if [[ "$focus" == *" $package/"* ]]; then
        stage="checking that the app retained focus"
        sleep 5
        adb shell dumpsys window windows | grep -F 'mCurrentFocus=' | grep -F " $package/"
        stage="checking recurring frame callbacks"
        adb logcat -d -v raw VpnRouter:I '*:S' | tr -d '\r' |
            grep -Fx 'Android 6 frame clock delivered two callbacks'
        exit 0
    fi
    sleep 1
done
diagnose
exit 1
