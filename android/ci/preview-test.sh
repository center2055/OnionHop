#!/usr/bin/env bash
# Uses the shrunk build the way a person does: taps Connect, and asks the probe app whether Tor is used.
# The unit and instrumented tests run on the debug build, so only this shows whether shrinking broke something.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.test
. ci/phone.sh

# Android sometimes resets this a moment after the installation. Then its dialog would wait for a tap for ever.
allow_vpn() {
  adb shell appops set "$pkg" ACTIVATE_VPN allow
  sleep 1
  adb shell appops get "$pkg" ACTIVATE_VPN | grep -q allow
}

install_app
open_app
sleep 4
adb exec-out screencap -p > "$out/preview-1-start.png"
tap Connect
sleep 3
adb exec-out screencap -p > "$out/preview-2-country.png"
wait_until 20 allow_vpn || { echo "FAILED: the VPN permission cannot be given"; exit 1; }
tap Continue
connected=1; wait_until 200 tor_is yes || connected=0
sleep 2
adb exec-out screencap -p > "$out/preview-3-connected.png"
adb logcat -d -s AndroidRuntime:E | grep -A 12 "$pkg" || true
[ "$connected" = 1 ] || { echo "FAILED: no Tor through the shrunk build: $answer"; exit 1; }
tap Disconnect
wait_until 30 tor_is no || { echo "FAILED: still through Tor after Disconnect"; exit 1; }
echo "OK: the shrunk build connects and disconnects"
