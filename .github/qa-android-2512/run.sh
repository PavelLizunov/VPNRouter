#!/usr/bin/env bash
set -euo pipefail
device_dir="$RUNNER_TEMP/device"
out="$device_dir/results"
mkdir -p "$out" "$device_dir"/{hotfix,stable}
export ANDROID_AVD_HOME="$device_dir/avds"
mkdir -p "$ANDROID_AVD_HOME"
{
  uname -m
  nproc
  uptime
  free -h
  df -h "$RUNNER_TEMP"
  ls -l /dev/kvm
  dotnet --list-sdks
  ps -eo comm | sort | uniq -c | rg 'dotnet|java|msbuild|emulator' || true
} | tee "$out/preflight.txt"
gh run download 46259999869 --repo PavelLizunov/VPNRouter -n android-device-test-0564104be51329ebc68155d1d48dccca56c9e19a -D "$device_dir/hotfix"
gh release download v2.51.1 --repo PavelLizunov/VPNRouter -p VPNRouter-v2.51.1-android-arm64.apk -D "$device_dir/stable"
HOTFIX_APK=$(find "$device_dir/hotfix" -name '*.apk' -type f)
BASELINE_APK="$device_dir/stable/VPNRouter-v2.51.1-android-arm64.apk"
export HOTFIX_APK BASELINE_APK
printf '%s  %s\n' 4f1a21a0dd1cb38735c85a814bb670ea1556134b1aa19d31d169769e5efc215a "$HOTFIX_APK" e5876c245dfcf818fc25f8cd8ce8091864a298a26d8d31f8d1cfa890f7094a3c "$BASELINE_APK" | sha256sum -c
unset GH_TOKEN
export PATH="$ANDROID_HOME/platform-tools:$ANDROID_HOME/emulator:$ANDROID_HOME/cmdline-tools/latest/bin:$PATH"
export ANDROID_SERIAL=emulator-5554
sudo setfacl -m "u:$(id -un):rw" /dev/kvm
image_id='system-images;android-34;google_apis;x86_64'
sdkmanager --install 'emulator' 'platform-tools' "$image_id" > "$device_dir/sdk.log" || { tail -c 2500 "$device_dir/sdk.log"; exit 1; }
emulator -accel-check
echo no | avdmanager create avd -f -n vpnrouter-qa -k "$image_id" -d pixel_6
emulator -avd vpnrouter-qa -port 5554 -accel on -cores 2 -memory 3072 -no-window -noaudio -no-boot-anim -gpu swiftshader_indirect -no-snapshot > "$device_dir/emulator.log" 2>&1 &
emu_pid=$!
trap 'adb emu kill >/dev/null 2>&1 || true' EXIT
timeout 300 adb wait-for-device
for n in $(seq 1 100); do
  [[ "$(adb shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" != 1 ]] || break
  kill -0 "$emu_pid" || { tail -30 "$device_dir/emulator.log"; exit 1; }
  sleep 3
done
[[ "$(adb shell getprop sys.boot_completed | tr -d '\r')" == 1 ]]
adb root
timeout 90 adb wait-for-device
{
  adb shell id
  adb shell getprop ro.build.version.sdk
  adb shell getprop ro.product.cpu.abilist
  adb shell getprop ro.dalvik.vm.native.bridge
} | tee "$out/avd.txt"
adb shell getprop ro.product.cpu.abilist | grep -q arm64-v8a
adb shell input keyevent KEYCODE_WAKEUP
adb shell wm dismiss-keyguard
adb shell settings put global window_animation_scale 0
adb shell settings put global transition_animation_scale 0
adb shell settings put global animator_duration_scale 0
tools_dir=$(find "$ANDROID_HOME/build-tools" -mindepth 1 -maxdepth 1 -type d | grep -E '/[0-9]+\.[0-9]+\.[0-9]+$' | sort -V | tail -1)
android_jar=$(find "$ANDROID_HOME/platforms" -name android.jar | grep -E '/android-[0-9]+/' | sort -V | tail -1)
keytool -genkeypair -keystore "$device_dir/fixtures.jks" -storepass fixturepw -keypass fixturepw -alias fixture -keyalg RSA -keysize 2048 -dname CN=DisposableFixture -validity 2 >/dev/null 2>&1
for app in first second; do
  app_dir="$device_dir/$app"
  mkdir -p "$app_dir"
  cat > "$app_dir/AndroidManifest.xml" <<MANIFEST
<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="qa.vpnrouter.$app" android:versionCode="1" android:versionName="1">
  <uses-sdk android:minSdkVersion="23" android:targetSdkVersion="34" />
  <uses-permission android:name="android.permission.INTERNET" />
  <application android:label="VPN test $app" android:hasCode="false">
    <activity android:name="android.app.Activity" android:exported="true"><intent-filter><action android:name="android.intent.action.MAIN"/><category android:name="android.intent.category.LAUNCHER"/></intent-filter></activity>
  </application>
</manifest>
MANIFEST
  "$tools_dir/aapt" package -f -M "$app_dir/AndroidManifest.xml" -I "$android_jar" -F "$app_dir/raw.apk"
  "$tools_dir/zipalign" -f 4 "$app_dir/raw.apk" "$app_dir/aligned.apk"
  "$tools_dir/apksigner" sign --ks "$device_dir/fixtures.jks" --ks-pass pass:fixturepw --out "$app_dir/app.apk" "$app_dir/aligned.apk"
done
export FIRST_APK="$device_dir/first/app.apk" SECOND_APK="$device_dir/second/app.apk"
export ADB_BIN="$ANDROID_HOME/platform-tools/adb" OUTPUT_ROOT="$out"
if [[ -f .github/qa-android-2512/avd-driver.py ]]; then
  python3 -u .github/qa-android-2512/avd-driver.py
else
  adb install "$HOTFIX_APK"
  adb shell monkey -p com.ninitux.vpnrouter -c android.intent.category.LAUNCHER 1
  sleep 8
  if ! adb shell pidof com.ninitux.vpnrouter; then
    adb logcat -b crash -d -t 100 | tail -60
    exit 1
  fi
  adb shell dumpsys activity activities | grep -m 1 -E 'mResumedActivity|topResumedActivity' > "$out/foreground.txt" || true
  echo "APK startup smoke passed; uninstall cases require the device driver."
fi
