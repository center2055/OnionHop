#!/usr/bin/env bash
# Connects on a network that blocks Tor, once like a provider that blocks all public relays and once like one that also
# lets nothing but web traffic through. Changes the firewall of the machine it runs on, so it only works in CI. Runs
# after preview-test.sh, which leaves the app installed, set up, disconnected, and sure that the direct way works.
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] || { echo "Only for GitHub Actions: this changes the firewall"; exit 1; }
cd "$(dirname "$0")/.."
out="$PWD/ci-out"; mkdir -p "$out"
pkg=io.github.center2055.onionhop.test
. ci/phone.sh
relays_url='https://onionoo.torproject.org/details?type=relay&running=true&fields=or_addresses'

rule() { sudo iptables -A censor "$@"; }
finish() {
  local status=$?
  sudo iptables -D OUTPUT -j censor 2>/dev/null || true
  [ "$status" = 0 ] || { screen_texts "The app" || true; }
  exit "$status"
}
trap finish EXIT

connect() { # <what is blocked> <seconds>
  open_app >/dev/null
  local began=$SECONDS
  tap Connect
  wait_until "$2" tor_is yes || { echo "FAILED: $1: no Tor within $2 seconds"; return 1; }
  echo "OK: $1: connected after $((SECONDS - began)) s"
  screen_texts "The app"
  tap Disconnect
  wait_until 30 tor_is no || { echo "FAILED: $1: still through Tor after Disconnect"; return 1; }
}

command -v ipset >/dev/null || sudo NEEDRESTART_SUSPEND=1 apt-get install -y -qq ipset >/dev/null
sudo ipset create relays hash:ip maxelem 100000
curl -sSf -m 60 --retry 3 "$relays_url" | python3 -c '
import json, sys
for address in {a.rsplit(":", 1)[0] for r in json.load(sys.stdin)["relays"] for a in r["or_addresses"] if a[0] != "["}:
    print("add relays", address)
' | sudo ipset restore
count="$(sudo ipset list relays | grep -c '^[0-9]')"
[ "$count" -gt 3000 ] || { echo "FAILED: only $count relays in the list"; exit 1; }

sudo iptables -N censor
rule -o lo -j RETURN
rule -m set --match-set relays dst -j DROP
sudo iptables -I OUTPUT -j censor
connect "All $count public relays blocked" 420

rule -p tcp -m multiport --dports 80,443 -j RETURN
rule -p udp --dport 53 -j RETURN
rule -d 168.63.129.16 -j RETURN # the machine itself needs it
rule -j DROP
connect "Relays blocked, and only web traffic allowed" 540
sudo iptables -nvxL censor | awk '$3 == "DROP" { print "Packets dropped by rule " ++n ": " $1 }'
