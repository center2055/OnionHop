#!/usr/bin/env bash
# Tries helper, tunnel and block on a Linux of its own, a container with its own network:
#   bash ci/tunnel-linux.sh <image, such as debian:13> <folder of ci/build-command-line.sh> <folder with OnionHop.Tests>
# What happens in there is in tunnel-linux-inside.sh. From out here all packets of the container are recorded, and packets.py
# says whether something got past Tor. The result is in artifacts/tunnel-linux.txt. It never fails, because every failed run
# sends a mail.
set -uo pipefail
cd "$(dirname "$0")/.."

if [ -z "${CI:-}" ] || [ -z "${ONIONHOP_DISPOSABLE_MACHINE:-}" ]; then
  echo "This changes networks and firewalls, so it runs only on machines that are thrown away afterwards."
  exit 0
fi

image=$1 folder=$(cd "$2" && pwd) tests=$(cd "$3" && pwd) shared=$(mktemp -d)
mkdir -p artifacts
result="$PWD/artifacts/tunnel-linux.txt"
: > "$result"
chmod 777 "$shared"

say() { printf '%s\n' "$@" | tee -a "$result"; }

say "== $image"
# For the container in which systemd answers the questions for names.
awk '/^nameserver/ {print $2; exit}' /run/systemd/resolve/resolv.conf > "$shared/upstream.txt"
docker network create --ipv6 --subnet fd77:77::/64 lab > /dev/null
network=$(docker network inspect lab --format '{{.Id}}')
dotnet=$(dirname "$(readlink -f "$(command -v dotnet)")")
start=(docker run -d --name lab --network lab -v "$folder:/unpacked:ro" -v "$tests:/tests:ro" -v "$dotnet:/dotnet:ro" -v "$PWD/ci:/ci:ro" -v "$shared:/shared" --device /dev/net/tun)
case "$image" in
  # The way of a real computer: systemd starts everything and answers all questions for names.
  *+systemd)
    docker build -q -t with-systemd - > /dev/null <<BUILD
FROM ${image%+systemd}
RUN apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --no-install-recommends systemd-sysv systemd-resolved ufw > /dev/null
CMD ["/sbin/init"]
BUILD
    "${start[@]}" --privileged --cgroupns=host -v /sys/fs/cgroup:/sys/fs/cgroup:rw --tmpfs /run --tmpfs /tmp with-systemd > /dev/null
    ;;
  *) "${start[@]}" --cap-add NET_ADMIN "$image" sleep infinity > /dev/null ;;
esac

if ! timeout 400 docker exec -e CI -e ONIONHOP_DISPOSABLE_MACHINE lab bash /ci/tunnel-linux-inside.sh prepare > artifacts/prepare.txt 2>&1; then
  say "WRONG the container could not be prepared" "$(tail -15 artifacts/prepare.txt)"
fi

sudo dumpcap -q -i "br-${network:0:12}" -w /tmp/lab.pcapng 2> /dev/null &
until [ -s /tmp/lab.pcapng ] || ! kill -0 $!; do sleep 0.2; done
timeout 1500 docker exec -e CI -e ONIONHOP_DISPOSABLE_MACHINE lab bash /ci/tunnel-linux-inside.sh try 2>&1 | tee -a "$result"
sleep 1
sudo pkill -INT -x dumpcap
wait
sudo chmod a+r /tmp/lab.pcapng

say "== What went over the network"
if python3 ci/packets.py /tmp/lab.pcapng "$shared/marks.txt" "$shared/times.txt" artifacts/packets.txt; then say "$(cat artifacts/packets.txt)"; else say "WRONG the packets could not be read"; fi
docker rm -f lab > /dev/null
docker network rm lab > /dev/null
if grep -q '^WRONG' "$result"; then say RED; else say GREEN; fi
