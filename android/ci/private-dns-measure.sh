#!/usr/bin/env bash
# Measures what other apps notice when Private DNS in Android's settings is set to a fixed server. The app only warns
# about that, and this shows whether the warning is right. It reports and never fails, because every answer is a useful
# one. Runs after the other tests, which leave the app installed and set up.
set -uo pipefail
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.test
server=dns.google
. ci/phone.sh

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
trap 'restore; exit 0' EXIT
trap 'echo "Stopped: this took too long"; exit' TERM

# Every site is asked for only once in this script, or a remembered address would look like a working DNS.
load() { # <when> <site...>
  echo "$1:"; shift
  local site answer number=0 began
  for site in "$@"; do
    number=$((number + 1)); began=$SECONDS
    answer="$(timeout 25 adb shell content call --uri "$probe_uri" --method site --arg "https://$site/" \
      | sed -nE 's/.*site=([A-Za-z: ]+).*/\1/p')"
    echo "  Website $number: ${answer:-no answer} ($((SECONDS - began)) s)"
  done
}
connect() {
  open_app >/dev/null
  sleep 2
  on_screen Disconnect || tap Connect
  # The button says Disconnect as soon as the tunnel is open, which can be long before Tor is ready.
  wait_until 120 on_screen $'Connected\nYour apps go through Tor.'
}
# The notice is in the last row, which may be below the edge of a small screen. Afterwards the button is there again.
shows_notice() {
  on_screen "Some apps may not load" && return
  adb shell input swipe 160 500 160 200 1000
  local found=0; on_screen "Some apps may not load" || found=1
  adb shell input swipe 160 200 160 500 1000
  return "$found"
}

# What Android knows about the servers. The made-up addresses and the ones of the server stay recognisable.
name_addresses() {
  sed -E 's/\b198\.18\.0\.2\b/[our-dns]/g; s/\b2(4[1-9]|5[0-4])(\.[0-9]{1,3}){3}\b/[made-up]/g; s/\b8\.8\.(8\.8|4\.4)\b/[dns-google]/g' | hide_addresses | cut -c1-260
}
diagnose() {
  echo "--- what Android did with the server"
  adb logcat -d -v time \
    | grep -E 'alidat.*DnsTlsServer|Strict mode hostname res.*OK:|PROBE_PRIVDNS|updatePrivateDns|PRIVATE_DNS_BROKEN|Established by|OnionHop' \
    | tail -n 80 | name_addresses
  echo "---"
}

echo "MEASUREMENT: Private DNS with a fixed server. It says nothing about whether the tests have passed."
connect || { echo "Not measured: no connection"; exit; }
load "Connected, Private DNS as it was (${mode_before/null/automatic})" example.com www.debian.org www.eff.org

write_setting private_dns_specifier "$server"
write_setting private_dns_mode hostname
if wait_until 20 shows_notice; then echo "Home shows the notice: yes"; else echo "Home shows the notice: no"; fi
adb exec-out screencap -p > "$out/private-dns.png"
load "Connected, then set to a fixed server" example.org www.wikipedia.org www.kernel.org

tap Disconnect
wait_until 30 on_screen Connect || echo "Note: the app did not disconnect"
load "The same without OnionHop" example.net www.gnu.org www.python.org

compare() { # <title> <site...>
  echo "=== $1"; shift
  adb logcat -c || true
  if connect; then
    load "Right after connecting" "$1" "$2" "$3"
    sleep 70
    load "More than a minute later" "$4" "$5"
    diagnose
    tap Disconnect
    wait_until 30 on_screen Connect || echo "Note: the app did not disconnect"
  else
    echo "No connection"
  fi
}
compare "Fixed server, a usual connection" www.mozilla.org www.w3.org www.rust-lang.org www.postgresql.org www.apache.org
block_while_connecting
compare "Fixed server, blocking while connecting" www.sqlite.org www.openssl.org www.perl.org www.php.net www.ietf.org
block_while_connecting
