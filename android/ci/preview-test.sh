#!/usr/bin/env bash
# Uses the shrunk build the way a person does: taps Connect, and asks the probe app whether Tor is used.
# The unit and instrumented tests run on the debug build, so only this shows whether shrinking broke something.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.test

# Taps the middle of the element with exactly this text, and scrolls down to it if needed.
tap() {
  for _ in 1 2 3; do
    tap_visible "$1" && return
    adb shell input swipe 160 500 160 200 300
    sleep 2
  done
  echo "FAILED: \"$1\" is not on the screen"; return 1
}
tap_visible() {
  adb shell uiautomator dump /sdcard/ui.xml >/dev/null
  adb exec-out cat /sdcard/ui.xml > "$out/ui.xml"
  read -r x y < <(python3 - "$out/ui.xml" "$1" <<'PY'
import re, sys, xml.etree.ElementTree as tree
for node in tree.parse(sys.argv[1]).iter("node"):
    if sys.argv[2] in (node.get("text"), node.get("content-desc")):
        a, b, c, d = map(int, re.findall(r"\d+", node.get("bounds")))
        print((a + c) // 2, (b + d) // 2)
        break
PY
) || return 1
  adb shell input tap "$x" "$y"
}
probe() { adb shell content call --uri content://io.github.center2055.onionhop.probe --method tor | grep -o 'tor=[a-z]*' || true; }

adb install -r -g "$(ls app/build/outputs/apk/preview/*x86_64*.apk | head -n 1)"
adb shell appops set "$pkg" ACTIVATE_VPN allow
adb shell am start -W -n "$pkg/io.github.center2055.onionhop.MainActivity"
sleep 4
adb exec-out screencap -p > "$out/preview-1-start.png"
tap Connect
sleep 3
adb exec-out screencap -p > "$out/preview-2-country.png"
tap Continue
answer=""
for _ in $(seq 40); do
  answer="$(probe)"; [ "$answer" = tor=yes ] && break
  sleep 5
done
sleep 2
adb exec-out screencap -p > "$out/preview-3-connected.png"
adb logcat -d -s AndroidRuntime:E | grep -A 12 "$pkg" || true
[ "$answer" = tor=yes ] || { echo "FAILED: no Tor through the shrunk build: $answer"; exit 1; }
tap Disconnect
sleep 5
[ "$(probe)" = tor=no ] || { echo "FAILED: still through Tor after Disconnect"; exit 1; }
echo "OK: the shrunk build connects and disconnects"
