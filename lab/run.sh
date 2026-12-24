#!/bin/bash
# Throwaway experiment E2 (Linux): block first, then the tunnel program, then Tor.
# Everything happens in network namespaces of a disposable machine.
if [ "$ONIONHOP_DISPOSABLE_MACHINE" != "1" ]; then
    echo "This script changes networks. It only runs on a disposable machine."
    exit 0
fi
cd "$(dirname "$0")/.." || exit 0
OUT="$PWD/out"
mkdir -p "$OUT"
LAB="$PWD/lab"
export DEBIAN_FRONTEND=noninteractive

SINGBOX=1.14.9
SINGBOX_SHA=24cadd90f6907ea0c5786a7dd61a3bfc1aa6b6fd0c4455fcf8737b57f6018f33
TOR=16.0.4
BRIDGES_AT=421dba37d4f5e2db551aba89f824e7296e25fb44

sudo mkdir -p /opt/lab /tmp/lab
sudo chmod 755 /opt/lab
sudo chmod 1777 /tmp/lab

which nft iptables iptables-legacy ip6tables firewall-cmd ufw > "$OUT/tools-before-install.txt" 2>&1
uname -r >> "$OUT/tools-before-install.txt"

(
    sudo apt-get update -qq
    sudo apt-get install -y -qq --no-install-recommends nftables iptables dnsmasq-base udhcpc busybox tcpdump \
        bridge-utils iputils-ping
) > /tmp/lab/apt.log 2>&1 &
APT=$!

(
    set -e
    mkdir -p /tmp/lab/dl-sb && cd /tmp/lab/dl-sb
    curl -fsSL --retry 5 --retry-all-errors -o sb.tar.gz \
        "https://github.com/SagerNet/sing-box/releases/download/v$SINGBOX/sing-box-$SINGBOX-linux-amd64.tar.gz"
    echo "$SINGBOX_SHA  sb.tar.gz" | sha256sum -c -
    tar -xzf sb.tar.gz
    sudo install -m 755 sing-box-*/sing-box /opt/lab/sing-box
) > /tmp/lab/dl-sb.log 2>&1 &
SB=$!

(
    set -e
    mkdir -p /tmp/lab/dl-tor && cd /tmp/lab/dl-tor
    REL="$TOR/tor-expert-bundle-linux-x86_64-$TOR.tar.gz"
    curl -fsSL --retry 1 -o tor.tar.gz "https://dist.torproject.org/torbrowser/$REL" \
        || curl -fsSL --retry 5 -o tor.tar.gz "https://archive.torproject.org/tor-package-archive/torbrowser/$REL"
    tar -xzf tor.tar.gz
    sudo cp -r tor /opt/lab/
    sudo chmod -R a+rX /opt/lab
) > /tmp/lab/dl-tor.log 2>&1 &
TB=$!

(
    set -e
    sudo mkdir -p /opt/lab/bridges && cd /tmp/lab
    for f in "builtin 802475d1d5210ad800f17d262c9d831b724e7d043a927afe23eadc7a2d76ee87" \
             "obfs4 6826dcc416ad2d3723c154bc663d3cbfbc5ddcd272fe6e1d53c2978939695c04" \
             "webtunnel 8ce3bf06c049942684f45b3784e2bda4d1cabe57b33e0b46eff109529fe0f248"; do
        set -- $f
        curl -fsSL --retry 5 --retry-all-errors -o "$1.txt" \
            "https://raw.githubusercontent.com/center2055/OnionHop/$BRIDGES_AT/android/app/src/main/assets/bridges/$1.txt"
        echo "$2  $1.txt" | sha256sum -c -
        sudo cp "$1.txt" /opt/lab/bridges/
    done
) > /tmp/lab/dl-bridges.log 2>&1 &
BR=$!

for image in debian:13 ubuntu:24.04 fedora:latest archlinux:latest busybox:stable; do
    timeout 240 docker pull -q "$image" > /dev/null 2>&1 &
done

wait $APT; echo "packages: exit $?" | tee -a "$OUT/setup.txt"
wait $SB; echo "sing-box: exit $?" | tee -a "$OUT/setup.txt"
wait $TB; echo "tor: exit $?" | tee -a "$OUT/setup.txt"
wait $BR; echo "bridges: exit $?" | tee -a "$OUT/setup.txt"
/opt/lab/sing-box version 2>&1 | head -1 | tee -a "$OUT/setup.txt"
LD_LIBRARY_PATH=/opt/lab/tor /opt/lab/tor/tor --version 2>&1 | head -1 | tee -a "$OUT/setup.txt"

sudo useradd --create-home --shell /bin/bash labuser 2>/dev/null
# the normal user must be able to read the test programs
sudo mkdir -p /opt/lab/code && sudo cp "$LAB"/*.py /opt/lab/code/ && sudo chmod -R a+rX /opt/lab/code
# the limit of the step is 45 minutes, this one is far below it
sudo ONIONHOP_DISPOSABLE_MACHINE=1 timeout -k 20 1500 python3 /opt/lab/code/e2.py "$OUT" "$@" 2>&1 | tee "$OUT/progress.txt"
sudo chown -R "$(id -u)" "$OUT"
exit 0
