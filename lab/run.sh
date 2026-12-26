#!/bin/bash
# Experiment E1 on Linux. Runs only on a throwaway machine of GitHub and never ends as failed.
if [ "$ONIONHOP_DISPOSABLE_MACHINE" != "1" ]; then
  echo "This script changes network settings. It runs only on a throwaway machine."
  exit 0
fi
cd "$(dirname "$0")/.." || exit 0
ROOT="$PWD"
OUT="$ROOT/out"
DL="$ROOT/dl"
mkdir -p "$OUT" "$DL/box" "$DL/tor"
echo "# E1 on Linux: the script stopped before its end" > "$OUT/result.md"
exec > >(tee "$OUT/run.txt") 2>&1

SING_BOX=1.14.9
SING_BOX_SHA=24cadd90f6907ea0c5786a7dd61a3bfc1aa6b6fd0c4455fcf8737b57f6018f33
TOR=16.0.4
COUNTRY=de
get() { curl -fsSL --connect-timeout 20 --max-time 150 --retry 3 --retry-all-errors -o "$2" "$1"; }

setup_box() {
  get "https://github.com/SagerNet/sing-box/releases/download/v$SING_BOX/sing-box-$SING_BOX-linux-amd64.tar.gz" "$DL/box.tar.gz" || return 1
  echo "$SING_BOX_SHA  $DL/box.tar.gz" | sha256sum -c - || return 1
  tar -xzf "$DL/box.tar.gz" -C "$DL/box" --strip-components=1
}

setup_tor() {
  local name="tor-expert-bundle-linux-x86_64-$TOR.tar.gz" base
  for base in "https://dist.torproject.org/torbrowser/$TOR" "https://archive.torproject.org/tor-package-archive/torbrowser/$TOR"; do
    get "$base/$name" "$DL/$name" && get "$base/sha256sums-signed-build.txt" "$DL/tor-sums.txt" || continue
    (cd "$DL" && grep " $name\$" tor-sums.txt | sha256sum -c -) || continue
    tar -xzf "$DL/$name" -C "$DL/tor"
    return 0
  done
  return 1
}

setup_lists() {
  get "https://raw.githubusercontent.com/SagerNet/sing-geoip/rule-set/geoip-$COUNTRY.srs" "$DL/geoip-$COUNTRY.srs"
  get "https://raw.githubusercontent.com/SagerNet/sing-geosite/rule-set/geosite-category-ads-all.srs" "$DL/geosite-category-ads-all.srs"
}

setup_tools() {
  local missing=""
  command -v tcpdump >/dev/null || missing="$missing tcpdump"
  command -v dnsmasq >/dev/null || missing="$missing dnsmasq-base"
  command -v dbus-daemon >/dev/null || missing="$missing dbus-daemon"
  echo "missing packages:${missing:- none}"
  [ -z "$missing" ] && return 0
  sudo timeout 60 apt-get update -qq
  sudo DEBIAN_FRONTEND=noninteractive timeout 120 apt-get install -y -qq --no-install-recommends $missing >/dev/null
}

setup_box > "$OUT/setup-box.txt" 2>&1 & A=$!
setup_tor > "$OUT/setup-tor.txt" 2>&1 & B=$!
setup_lists > "$OUT/setup-lists.txt" 2>&1 & C=$!
setup_tools > "$OUT/setup-tools.txt" 2>&1 & D=$!
wait $A || { echo "sing-box is missing" | tee "$OUT/result.md"; exit 0; }
wait $B || echo "the Tor bundle is missing"
wait $C || echo "a real list is missing"
wait $D || echo "a system package is missing"
cat "$OUT"/setup-*.txt

sudo mkdir -p /opt/lab/lists /opt/lab/w /opt/apps "/opt/apps/Named App" /opt/onionhop/core /opt/onionhop/tor/pluggable_transports /opt/onionhop/tor/data
sudo cp lab/*.py /opt/lab/
sudo cp "$DL/box/sing-box" /opt/onionhop/core/
if [ -d "$DL/tor/tor" ]; then
  sudo cp -r "$DL"/tor/tor/. /opt/onionhop/tor/
  sudo cp "$DL"/tor/data/geoip* /opt/onionhop/tor/data/
fi
# The test programs are copies of Python: a symbolic link would show the path of the original.
PY="$(readlink -f /usr/bin/python3)"
for name in /opt/apps/torapp /opt/apps/directapp /opt/apps/blockedapp /opt/apps/otherapp "/opt/apps/Named App/namedapp" \
            /opt/onionhop/tor/faketor /opt/onionhop/tor/pluggable_transports/bridgeprog; do
  sudo cp "$PY" "$name"
done
sudo chmod -R a+rX /opt/lab /opt/apps /opt/onionhop
sudo chmod a+x /opt/apps/* "/opt/apps/Named App/namedapp" /opt/onionhop/core/sing-box

# Rule sets made here
BOX=/opt/onionhop/core/sing-box
mkdir -p "$DL/lists"
echo '{"version":2,"rules":[{"ip_cidr":["203.0.112.0/23","2001:db8:cc::/48","2001:db8:cb::/48"]}]}' > "$DL/lists/lab-xx.json"
echo '{"version":2,"rules":[{"ip_cidr":["198.51.100.0/24","2001:db8:bb::/48"]}]}' > "$DL/lists/lab-yy.json"
echo '{"version":2,"rules":[{"ip_cidr":["203.0.112.0/24","2001:db8:cb::/48"]}]}' > "$DL/lists/lab-both.json"
echo '{"version":2,"rules":[{"domain_suffix":["ads.example","adscc.example"]}]}' > "$DL/lists/lab-ads.json"
echo '{"version":2,"rules":[{"domain_suffix":["catd.example"]}]}' > "$DL/lists/lab-catd.json"
for file in "$DL"/lists/*.json; do
  "$BOX" rule-set compile "$file" -o "${file%.json}.srs"
done
sudo cp "$DL"/lists/*.srs /opt/lab/lists/
mkdir -p "$OUT/lists"; cp "$DL"/lists/* "$OUT/lists/"

LAB_REAL_COUNTRY=""; LAB_REAL_COUNTRY_NET=""; LAB_REAL_ADS=""
if [ "$(head -c 3 "$DL/geoip-$COUNTRY.srs" 2>/dev/null)" = SRS ] && [ "$(head -c 3 "$DL/geosite-category-ads-all.srs" 2>/dev/null)" = SRS ]; then
  sudo cp "$DL"/*.srs /opt/lab/lists/
  "$BOX" rule-set decompile "$DL/geoip-$COUNTRY.srs" -o "$DL/country.json"
  LAB_REAL_COUNTRY_NET="$(python3 -I - "$DL/country.json" <<'PY'
import ipaddress, json, sys
rules = json.load(open(sys.argv[1]))["rules"]
nets = [ipaddress.ip_network(n) for r in rules for n in r.get("ip_cidr", []) if ":" not in n]
big = sorted((n for n in nets if n.prefixlen <= 18), key=lambda n: n.prefixlen)
print(str(big[0].network_address).rsplit(".", 1)[0] + ".")
PY
)"
  [ -n "$LAB_REAL_COUNTRY_NET" ] && LAB_REAL_COUNTRY="$COUNTRY"
  "$BOX" rule-set decompile "$DL/geosite-category-ads-all.srs" -o "$DL/ads.json"
  LAB_REAL_ADS="$(python3 -I - "$DL/ads.json" <<'PY'
import json, sys
names = []
for rule in json.load(open(sys.argv[1]))["rules"]:
    found = rule.get("domain_suffix", [])
    names += [found] if isinstance(found, str) else found
print(sorted((n.lstrip(".") for n in names if n.count(".") >= 1), key=len)[0])
PY
)"
fi
echo "real name list, a name of it has ${#LAB_REAL_ADS} letters; real country list: ${LAB_REAL_COUNTRY:-none}, test net inside it: ${LAB_REAL_COUNTRY_NET}0/24"

{
  echo "- sing-box: $("$BOX" version | head -1)"
  echo "- Tor: $(LD_LIBRARY_PATH=/opt/onionhop/tor /opt/onionhop/tor/tor --version 2>/dev/null | head -1)"
  echo "- System: $(. /etc/os-release; echo "$PRETTY_NAME"), kernel $(uname -r), $(systemctl --version | head -1)"
} > "$OUT/versions.txt"
# How many relays of the real network listen on port 53? Only the numbers are kept.
get "https://onionoo.torproject.org/details?type=relay&running=true&fields=or_addresses,flags" "$DL/relays.json" && python3 -I - "$DL/relays.json" >> "$OUT/versions.txt" <<'PY'
import json, sys
relays = json.load(open(sys.argv[1]))["relays"]
on53 = [r for r in relays if any(a.rsplit(":", 1)[1] == "53" for a in r.get("or_addresses", []))]
print(f"- Relays of the real network that run now: {len(relays)}, with port 53: {len(on53)}, of them with the flag Guard: {sum('Guard' in r.get('flags', []) for r in on53)}")
PY
cat "$OUT/versions.txt"

sudo -E env LAB_OUT="$OUT" LAB_REAL_COUNTRY="$LAB_REAL_COUNTRY" LAB_REAL_COUNTRY_NET="$LAB_REAL_COUNTRY_NET" LAB_REAL_ADS="$LAB_REAL_ADS" PYTHONDONTWRITEBYTECODE=1 \
  timeout --kill-after=20 1300 python3 /opt/lab/lab.py $LAB_WORLDS
echo "lab.py ended with $?"
sudo chown -R "$(id -u):$(id -g)" "$OUT" 2>/dev/null
# Nothing of the real world leaves this machine but the results: no capture, no log with real addresses.
rm -f "$OUT"/real/*.log "$OUT"/real/*.jsonl "$OUT"/orea/*.log "$OUT"/orea/*.jsonl
for file in "$OUT"/*/*.log; do
  [ -f "$file" ] && [ "$(stat -c %s "$file")" -gt 3000000 ] && { head -c 1500000 "$file"; echo "... cut ..."; tail -c 500000 "$file"; } > "$file.cut" && mv "$file.cut" "$file"
done
du -sh "$OUT"
exit 0
