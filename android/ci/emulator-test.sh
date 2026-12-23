#!/usr/bin/env bash
# Runs on the GitHub runner with a booted emulator. The app and test APKs are already built.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.debug
. ci/phone.sh
apk() { ls "$1"/*"$2"*.apk | head -n 1; }

adb wait-for-device
adb install -r -g "$(apk app/build/outputs/apk/debug x86_64)"
adb install -r -g "$(apk app/build/outputs/apk/androidTest/debug androidTest)"
adb shell appops set "$pkg" ACTIVATE_VPN allow
adb install -r "$(apk probe/build/outputs/apk/debug probe)"
# An emulator sometimes boots without a working network. That says nothing about the app.
# Old images have no nc, and then nothing is checked.
online() { adb shell 'toybox | grep -qw nc || { echo yes; exit; }; echo | toybox nc -w 5 1.1.1.1 80 >/dev/null 2>&1 && echo yes' | grep -q yes; }
for try in 1 2 3 4 5 6 7 8 9 10 11 12; do
  online && break
  [ "$try" = 12 ] && { echo "The emulator has no network"; exit 1; }
  [ "$try" = 4 ] && adb shell 'svc wifi disable; svc data disable; sleep 2; svc data enable; svc wifi enable'
  sleep 5
done
adb logcat -c || true # Android 8 sometimes refuses
gallery=io.github.center2055.onionhop.gallery.GalleryTest
instrument() { adb shell am instrument -w "$@" "$pkg.test/androidx.test.runner.AndroidJUnitRunner"; }
instrument -e notClass "$gallery" | tee "$out/instrument.txt" || true
adb exec-out screencap -p > "$out/screen.png" || true
# Pictures of all screens. They look the same everywhere, so one version of Android is enough.
api="$(adb shell getprop ro.build.version.sdk | tr -d '\r')"
if [ "$api" = 35 ]; then
  instrument -e class "$gallery" | tee "$out/gallery.txt" || true
  adb pull "/sdcard/Android/data/$pkg/files/gallery" "$out/" || true
fi
shrunk=0; ./ci/preview-test.sh 2>&1 | tee "$out/preview.txt" || shrunk=1
rough=0
if [ "$shrunk" = 0 ] && { [ "$api" = 26 ] || [ "$api" = 35 ]; }; then
  ./ci/rough-test.sh 2>&1 | tee "$out/rough.txt" || rough=1
fi
censored=0
if [ "$shrunk" = 0 ] && { [ "$api" = 33 ] || [ "$api" = 36 ]; }; then
  ./ci/censored-test.sh 2>&1 | tee "$out/censored.txt" || censored=1
fi
# Only a measurement, whatever comes out of it. Last, because it changes a setting of the device.
if [ "$shrunk" = 0 ] && [ "$api" = 35 ]; then
  timeout -k 30 600 ./ci/private-dns-measure.sh 2>&1 | tee "$out/private-dns.txt" || true
fi
# Only this app's lines and crashes, and no addresses: the file is public.
adb logcat -d -s OnionHop:* ConnectTest:* TestRunner:* AndroidRuntime:* DEBUG:* ActivityManager:E \
  | hide_addresses > "$out/logcat.txt" || true
[ "$shrunk" = 0 ]
[ "$rough" = 0 ]
[ "$censored" = 0 ]
# am instrument exits 0 even when tests fail.
grep -q '^OK (' "$out/instrument.txt"
if [ "$api" = 35 ]; then
  grep -q '^OK (' "$out/gallery.txt"
  ls "$out"/gallery/*.png >/dev/null
fi
