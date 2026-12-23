#!/usr/bin/env bash
# Treats the connected app the way real life does: no network for a while, an update, a killed process. Meanwhile the
# probe app watches for traffic that gets around Tor. Runs after preview-test.sh, which leaves the app installed, set up
# and disconnected. Ends at the first failure, because every step needs the connection of the one before.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.test
. ci/phone.sh
api="$(adb shell getprop ro.build.version.sdk | tr -d '\r')"
step="getting ready"
watcher=""
reason="a command did not work" # unless fail knows better

begin() { step="$1"; began=$SECONDS; }
ok() { echo "OK: $step ($((SECONDS - began)) s)${1:+, $1}"; }
fail() { reason="$1"; exit 1; }

airplane_mode() { # enable or disable
  if [ "$api" -ge 30 ]; then
    adb shell cmd connectivity airplane-mode "$1"
  else
    local on=1 state=true
    [ "$1" = enable ] || { on=0; state=false; }
    adb shell "su 0 settings put global airplane_mode_on $on
      su 0 am broadcast -a android.intent.action.AIRPLANE_MODE --ez state $state" >/dev/null
  fi
}
# The network below the VPN: "none" or a number.
default_network_is() { adb shell "dumpsys connectivity 2>/dev/null | grep -q 'Active default network: $1'"; }
go_offline() {
  airplane_mode enable
  wait_until 20 default_network_is none || fail "the emulator kept its network, so this tests nothing"
}
go_online() {
  airplane_mode disable
  wait_until 60 default_network_is '[0-9]' || fail "the emulator got no network back, which is not the app's fault"
}

# Some old emulators keep their network whatever they are told. The steps that need airplane mode are left out there.
can_go_offline() {
  local works=0
  airplane_mode enable
  wait_until 20 default_network_is none || works=1
  airplane_mode disable
  [ "$works" = 0 ] || return 1
  wait_until 60 kept || fail "the emulator got no network back, which is not the app's fault"
}

# Lets the probe app ask twice a second until stop_watch. The output goes to a file, because a background process that
# holds on to the pipe of this script would keep the CI job waiting.
start_watch() {
  timeout 400 adb shell content call --uri "$probe_uri" --method watch > "$out/watch.txt" 2>&1 &
  watcher=$!
  sleep 2
}
stop_watch() {
  probe stop >/dev/null
  wait "$watcher" || true
  watcher=""
  direct="$(watched direct)"; direct_seconds="$(watched direct_seconds)"
  [ -n "$direct" ] || fail "the probe app stopped watching"
  local unlisted; unlisted="$(watched unlisted)"
  [ "$unlisted" = 0 ] || echo "  Note: $unlisted answers came from an address that is not on Tor's list of exits"
}
watched() { sed -nE "s/.*[{ ]$1=([0-9]+).*/\1/p" "$out/watch.txt"; }
no_leak() { [ "$direct" = 0 ] || fail "$direct answers without Tor within $direct_seconds s"; }
gap() { [ "$direct" = 0 ] && echo "never tor=no" || echo "$direct times tor=no within $direct_seconds s"; }

runs_tor() { adb shell ps -A -w -o CMDLINE | grep -E "$pkg.*/lib(Tor|Lyrebird)\.so" >/dev/null; }
runs_no_tor() { ! runs_tor; }

finish() {
  local status=$?
  [ "$status" = 0 ] || echo "FAILED: $step: $reason"
  if [ -n "$watcher" ]; then
    probe stop >/dev/null
    kill "$watcher" 2>/dev/null || true
  fi
  [ "$status" = 0 ] || explain || true
  exit "$status"
}
# What the app shows, its own log, and what Android did with it.
explain() {
  echo "The last answer was: ${answer:-none}"
  open_app >/dev/null
  screen_texts "The app"
  if tap Settings >/dev/null && tap Log >/dev/null; then sleep 1; screen_texts "The app's log"; fi
  echo "Android:"
  adb logcat -d -v time -s ActivityManager:I Vpn:I | grep "$pkg" | tail -n 20 | hide_addresses
  adb shell dumpsys activity exit-info "$pkg" | grep -E 'timestamp|reason|description' | head -n 12 | hide_addresses
  airplane_mode disable
  adb shell am force-stop "$pkg"
  if wait_until 40 tor_is no; then
    echo "Without the app this emulator has internet."
  else
    echo "Without the app this emulator has no internet either, so the app may not be at fault."
  fi
}
screen_texts() {
  save_screen || return 0
  echo "$1:"
  python3 - "$out/ui.xml" <<'PY' | hide_addresses
import sys, xml.etree.ElementTree as tree
for node in tree.parse(sys.argv[1]).iter("node"):
    text = node.get("text") or node.get("content-desc")
    if text:
        print("  " + text.replace("\n", " "))
PY
}
trap finish EXIT

adb shell 'svc power stayon true; input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard' || true
open_app >/dev/null
began=$SECONDS
kept() { [ "$(probe own)" = own=kept ]; }
wait_until 60 kept || fail "the emulator has no internet without the app"
offline_works=yes
can_go_offline || offline_works=no

begin "1. Connect"
tap Connect
wait_until 120 tor_is yes || fail "no Tor within 2 minutes"
runs_tor || fail "the list of processes does not show Tor, so step 6 would prove nothing"
ok

begin "2. 20 seconds of airplane mode"
if [ "$offline_works" = yes ]; then
  start_watch
  go_offline
  sleep 20
  go_online
  wait_until 120 tor_is yes || fail "Tor did not come back within 2 minutes"
  stop_watch
  no_leak
  ok "never tor=no"
else
  echo "SKIPPED: $step: this emulator cannot go offline"
fi

begin "3. Update while connected"
start_watch
install_app >/dev/null || fail "Android did not install the update"
wait_until 120 tor_is yes || fail "Tor did not come back within 2 minutes"
stop_watch
ok "$(gap)"

begin "4. Killed while connected"
if [ "$(adb shell su 0 id -u 2>/dev/null | tr -d '\r')" = 0 ]; then
  start_watch
  adb shell "su 0 kill -9 \$(pidof $pkg)" || fail "the process could not be killed"
  wait_until 120 tor_is yes || fail "Tor did not come back within 2 minutes"
  stop_watch
  ok "$(gap)"
else
  echo "SKIPPED: $step: this emulator has no root"
fi

begin "5. Connect without internet, with \"Block internet while connecting\""
if [ "$offline_works" = yes ]; then
  open_app >/dev/null
  tap Settings
  tap "Block internet while connecting"
  tap Home
  tap Disconnect
  wait_until 20 on_screen Connect || fail "the app did not disconnect"
  go_offline
  start_watch
  tap Connect
  # Without an open tunnel the button would say Cancel. Going online before the tunnel is there would test nothing.
  wait_until 30 on_screen Disconnect || fail "the app does not block the internet"
  go_online
  wait_until 120 tor_is yes || fail "no Tor within 2 minutes"
  stop_watch
  no_leak
  ok "never tor=no"
else
  echo "SKIPPED: $step: this emulator cannot go offline"
fi

begin "6. Disconnect"
tap Disconnect
wait_until 30 tor_is no || fail "the internet did not come back without Tor"
wait_until 10 runs_no_tor || fail "Tor or lyrebird is still running"
ok
