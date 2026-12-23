#!/usr/bin/env bash
# Private DNS in Android's settings can be set to a fixed server. Android then sends every name to that server, through
# Tor, and only after it has checked the server. This tests that websites load as soon as the app says "Connected", that
# the app never says so while names do not work, and that nothing gets around Tor meanwhile. Runs after rough-test.sh,
# which leaves the app installed, set up and disconnected. Ends at the first failure.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.test
. ci/phone.sh
step="getting ready"
reason="a command did not work" # unless fail knows better

begin() { step="$1"; began=$SECONDS; }
ok() { echo "OK: $step ($((SECONDS - began)) s)${1:+, $1}"; }
fail() { reason="$1"; exit 1; }

read_setting() { adb shell settings get global "$1" | tr -d '\r'; }
write_setting() { # an empty value takes it away
  if [ -n "$2" ] && [ "$2" != null ]; then adb shell settings put global "$1" "$2"; else adb shell settings delete global "$1" >/dev/null; fi
}
mode_before="$(read_setting private_dns_mode)"
server_before="$(read_setting private_dns_specifier)"
restore() {
  write_setting private_dns_mode "$mode_before"
  write_setting private_dns_specifier "$server_before"
  [ "$(read_setting private_dns_mode)" = "$mode_before" ] || echo "Note: Private DNS could not be set back"
}
fixed_server() {
  write_setting private_dns_specifier "$1"
  write_setting private_dns_mode hostname
}

blocks=no
near_you=no
finish() {
  local status=$?
  trap - EXIT TERM
  [ "$status" = 0 ] || echo "FAILED: $step: $reason"
  # The settings of the device first, in case there is no time left for the rest.
  restore || true
  remove_counters || true
  if [ "$status" != 0 ]; then explain || true; fi
  if [ "$blocks" = yes ]; then block_while_connecting || true; fi
  if [ "$near_you" = yes ]; then reach_devices_near_you || true; fi
  exit "$status"
}
explain() {
  adb exec-out screencap -p > "$out/private-dns.png"
  screen_texts "The app"
  echo "What Android did with the server:"
  adb logcat -d -v time \
    | grep -E 'alidat.*DnsTlsServer|Strict mode hostname res|PROBE_PRIVDNS|updatePrivateDns|PRIVATE_DNS_BROKEN|Established by' \
    | tail -n 60 | name_addresses
  open_app >/dev/null
  if tap Settings >/dev/null && tap Log >/dev/null; then sleep 1; screen_texts "The app's log"; fi
  tap Home >/dev/null
}
# The made-up addresses and the ones of the server stay recognisable.
name_addresses() {
  sed -E 's/\b198\.18\.0\.2\b/[our-dns]/g; s/\b2(4[1-9]|5[0-4])(\.[0-9]{1,3}){3}\b/[made-up]/g; s/\b8\.8\.(8\.8|4\.4)\b/[dns-google]/g' | hide_addresses | cut -c1-260
}
trap finish EXIT
trap 'fail "this took too long"' TERM

# The title of Home: Connected, Checking and so on.
home_says() { save_screen && grep -q "content-desc=\"$1&#10;" "$out/ui.xml"; }
connected() { home_says Connected; }
# Returns as soon as the tunnel is open. With "Block internet while connecting" that is long before Tor is ready, and the
# screen does not show it.
start_connecting() {
  open_app >/dev/null
  vpn_before="$(vpn_network)"
  tap Connect
  wait_until 120 new_vpn || fail "no tunnel within 2 minutes"
  count_packets
}
new_vpn() {
  local now; now="$(vpn_network)"
  [ -n "$now" ] && [ "$now" != "$vpn_before" ]
}
wait_connected() { wait_until 120 connected || fail "Home does not say Connected within 2 minutes"; }
connect() {
  start_connecting
  wait_connected
}
disconnect() {
  tap Disconnect
  wait_until 30 on_screen Connect || fail "the app did not disconnect"
}
reach_devices_near_you() {
  tap Settings
  tap "Reach devices near you"
  tap Home
}

# Every site is asked for only once in this script, or a remembered address would look like a working DNS. A slow
# website is not the app's fault, but names that are not found are.
load() {
  local site number=0 loaded=0
  for site in "$@"; do
    number=$((number + 1))
    ask "Website $number" "$site"
    case "$site_answer" in
      loaded) loaded=$((loaded + 1)) ;;
      *UnknownHost*) try_another_name ;;
    esac
  done
  [ "$loaded" -ge $(($# - 1)) ] || fail "only $loaded of $# websites loaded"
}
ask() { # <what to call it> <site>
  local asked=$SECONDS
  site_answer="$(timeout 25 adb shell content call --uri "$probe_uri" --method site --arg "https://$2/" \
    | sed -nE 's/.*site=([A-Za-z: ]+).*/\1/p')" || true
  echo "  $1: ${site_answer:-no answer} ($((SECONDS - asked)) s)"
}
# Android asks for all names over one connection, so a route through Tor that has just died looks like names that do not
# work. Without a new check of the server those stay away for a minute.
other_sites=(www.sqlite.org www.openssl.org www.gnupg.org www.videolan.org www.perl.org)
try_another_name() {
  echo "  Note: a name was not found, so a second try was needed"
  [ "${#other_sites[@]}" -gt 0 ] || fail "names are not found again and again"
  sleep 5
  ask "Another website" "${other_sites[0]}"
  other_sites=("${other_sites[@]:1}")
  case "$site_answer" in *UnknownHost*) fail "names do not work" ;; esac
}

# Counts packets that leave by a real network: those of the probe app, and those that Android means for the network of
# the VPN, which are its questions to the server too. Android writes the number of that network into the lower half of
# the mark. Neither may ever happen while the tunnel is open.
chain=onionhop_test
counts=no
as_root() { adb shell "su 0 sh -c '$1'" 2>/dev/null; }
probe_uid="$(adb shell pm list packages -U | tr -d '\r' | sed -nE 's/^package:io\.github\.center2055\.onionhop\.probe uid:([0-9]+).*/\1/p')"
set_counters() { # <number of a network>
  local rules="" tables
  [ -n "$probe_uid" ] && [ -n "$1" ] || return 1
  for tables in "iptables -w 5" "ip6tables -w 5"; do
    rules+="$tables -N $chain 2>/dev/null; $tables -F $chain && $tables -A $chain -o lo -j RETURN
      $tables -A $chain -o tun+ -j RETURN && $tables -A $chain -m owner --uid-owner $probe_uid || exit 1
      $tables -A $chain -m mark --mark $1/0xffff || exit 1
      $tables -C OUTPUT -j $chain 2>/dev/null || $tables -I OUTPUT -j $chain || exit 1
    "
  done
  as_root "$rules"
}
remove_counters() {
  local tables
  for tables in "iptables -w 5" "ip6tables -w 5"; do
    as_root "$tables -D OUTPUT -j $chain; $tables -F $chain; $tables -X $chain" || true
  done
}
counted() { # 3 for the probe app, 4 for the network: the place of the rule
  as_root "iptables -w 5 -nvxL $chain; ip6tables -w 5 -nvxL $chain" \
    | awk -v rule="$1" '/^Chain/ { line = 0; next } /^ *pkts/ { next } NF { line++; if (line == rule) sum += $1 } END { print sum + 0 }'
}
phone_network() { adb shell dumpsys connectivity 2>/dev/null | tr -d '\r' | sed -nE 's/^Active default network: ([0-9]+).*/\1/p'; }
# The newest one, if the last VPN is still in the list.
vpn_network() {
  adb shell dumpsys connectivity 2>/dev/null | tr -d '\r' \
    | sed -nE 's/.*network\{([0-9]+)\}.*ni\{VPN .*/\1/p; s/.*\[([0-9]+) [A-Z|]*VPN\].*/\1/p' | sort -n | tail -n 1
}
# With a server that does not exist, Android takes the internet of every network for broken. Afterwards it checks them one
# by one, seconds apart, and changes to a better one as soon as that works again. The app then connects anew, as it should.
networks_settled() {
  local broken
  broken="$(adb shell dumpsys connectivity 2>/dev/null | tr -d '\r' | awk '
    /NetworkAgentInfo.*ni\{(WIFI|MOBILE|CELLULAR|Ethernet)[^}]* CONNECTED/ && /INTERNET/ && !/[&: ]VALIDATED/ { n++ } END { print n + 0 }')"
  [ "$broken" = 0 ]
}
# Without the VPN both must count, or their zero would prove nothing later.
try_counters() {
  [ "$(adb shell su 0 id -u 2>/dev/null | tr -d '\r')" = 0 ] || { echo "SKIPPED: packets around Tor: no root"; return; }
  set_counters "$(phone_network)" || { echo "SKIPPED: packets around Tor: this image cannot count them"; return; }
  load www.gnu.org
  local app network
  app="$(counted 3)"; network="$(counted 4)"
  if [ "$app" -gt 0 ] && [ "$network" -gt 0 ]; then
    counts=yes
    echo "The counters work: without the VPN they saw $app and $network packets"
  else
    echo "SKIPPED: packets around Tor: the counters saw $app and $network packets without the VPN"
  fi
}
count_packets() {
  [ "$counts" = yes ] || return 0
  set_counters "$(vpn_network)" || fail "the counters could not be set for this connection"
}
no_packets() {
  [ "$counts" = yes ] || return 0
  local app network
  app="$(counted 3)"; network="$(counted 4)"
  [ "$app" = 0 ] && [ "$network" = 0 ] || fail "$app packets of an app and $network for the VPN went around the tunnel"
}

adb shell 'svc power stayon true; input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard' || true
adb logcat -c || true
open_app >/dev/null
wait_until 30 on_screen Connect || fail "the app is not disconnected"

begin "0. Counters for packets around Tor"
try_counters
ok

begin "1. Fixed server, a usual connection"
fixed_server dns.google
connect
load example.com www.debian.org www.eff.org
no_packets
ok

begin "2. The setting for devices near you changes while connected"
reach_devices_near_you; near_you=yes
sleep 2 # The app waits a second before it replaces the tunnel.
count_packets
wait_until 30 connected || fail "Home does not say Connected any more"
load example.org www.wikipedia.org
no_packets
reach_devices_near_you; near_you=no
ok

begin "3. Killed while connected"
if [ "$(adb shell su 0 id -u 2>/dev/null | tr -d '\r')" = 0 ]; then
  adb shell "su 0 kill -9 \$(pidof $pkg)" || fail "the process could not be killed"
  sleep 3
  open_app >/dev/null
  wait_connected
  count_packets
  load www.kernel.org www.python.org
  no_packets
  ok
else
  echo "SKIPPED: $step: this emulator has no root"
fi
disconnect

begin "4. Fixed server, blocking while connecting"
block_while_connecting; blocks=yes
start_connecting
ask "Before Tor is ready" www.torproject.org
if [ "$site_answer" = loaded ]; then
  home_says Connecting && fail "a website loaded before Tor was ready"
  echo "  Note: Tor was ready before the website was, so this says nothing about names"
fi
no_packets
wait_connected
load www.mozilla.org www.w3.org www.rust-lang.org
no_packets
ok

begin "5. A server that does not exist"
disconnect
fixed_server private-dns.invalid
start_connecting
checking="" # Starts again with every try. First the app checks Tor itself, up to 50 s, and then waits 10 s for names.
until home_says "Private DNS blocks apps"; do
  if grep -q 'content-desc="Connected&#10;' "$out/ui.xml"; then fail "Home says Connected, but names cannot work"; fi
  if grep -q 'content-desc="Connecting&#10;' "$out/ui.xml"; then checking=""; fi
  if [ -z "$checking" ] && grep -q 'content-desc="Checking&#10;' "$out/ui.xml"; then checking=$SECONDS; fi
  [ $((SECONDS - ${checking:-$SECONDS})) -le 75 ] || fail "Home says nothing about Private DNS within 75 s"
  [ $((SECONDS - began)) -le 150 ] || fail "no Tor within 2 minutes"
done
no_packets
ok

begin "6. Back to Automatic"
write_setting private_dns_mode opportunistic
wait_until 60 networks_settled || echo "  Note: Android still takes a network for broken"
sleep 3 # So the app has seen a change of the network.
wait_until 60 connected || fail "Home does not say Connected within a minute"
count_packets
load example.net www.postgresql.org www.apache.org
no_packets
ok
disconnect
