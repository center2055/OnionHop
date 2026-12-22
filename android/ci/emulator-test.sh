#!/usr/bin/env bash
# Runs on the GitHub runner with a booted emulator. The app and test APKs are already built.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.debug
apk() { ls "$1"/*"$2"*.apk | head -n 1; }

adb wait-for-device
adb install -r -g "$(apk app/build/outputs/apk/debug x86_64)"
adb install -r -g "$(apk app/build/outputs/apk/androidTest/debug androidTest)"
adb shell appops set "$pkg" ACTIVATE_VPN allow
adb logcat -c || true # Android 8 sometimes refuses
adb shell am instrument -w "$pkg.test/androidx.test.runner.AndroidJUnitRunner" | tee "$out/instrument.txt" || true
adb shell am start -W -n "$pkg/io.github.center2055.onionhop.selftest.SelfTestActivity" >/dev/null
sleep 5
adb exec-out screencap -p > "$out/selftest.png" || true
adb logcat -d > "$out/logcat.txt" || true
# am instrument exits 0 even when tests fail.
grep -q '^OK (' "$out/instrument.txt"
