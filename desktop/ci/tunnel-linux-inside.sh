#!/usr/bin/env bash
# The part of tunnel-linux.sh that runs in the container, as its root:
#   bash tunnel-linux-inside.sh prepare | try
# It uses the command line as people do, as a user who may ask for the rights of root, and ends its programs by force.
set -uo pipefail

if [ -z "${CI:-}" ] || [ -z "${ONIONHOP_DISPOSABLE_MACHINE:-}" ]; then
  echo "This changes networks and firewalls, so it runs only on machines that are thrown away afterwards."
  exit 0
fi

. /etc/os-release
place=/unpacked
out=/tmp/out.txt err=/tmp/err.txt
block=/run/onionhop/block.json

say() { printf '%s\n' "$@" | hide; }
hide() { sed -E 's/([0-9]{1,3}\.){3}[0-9]{1,3}/[ip]/g; s/([0-9a-fA-F]{1,4}:){2,}[0-9a-fA-F:]*/[ip]/g'; }

# check <what it should be> <expected> <what came out>
check() {
  if [ "$2" = "$3" ]; then say "ok    $1"; else say "WRONG $1: expected '$2', got '$3'"; told; fi
}
told() { tail -n 10 "$err" 2> /dev/null | sed 's/^/        /' | cut -c1-300 | hide; }

has_systemd() { [ -d /run/systemd/system ]; }
has() { command -v "$1" > /dev/null; }
install_packages() {
  case "$ID" in
    debian | ubuntu) apt-get install -y -qq --no-install-recommends "$@" > /dev/null ;;
    fedora) dnf install -y -q "$@" > /dev/null 2>&1 ;;
    arch) pacman -S --noconfirm --needed "$@" > /dev/null ;;
  esac
}

# The first that answers in here. Docker's own server is out of the question: tunnel-linux.sh.
find_name_server() {
  python3 - $(cat /shared/upstream.txt) 9.9.9.9 1.1.1.1 8.8.8.8 <<'ASK'
import socket, sys
QUESTION = b"\x12\x34\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00\x05check\x0atorproject\x03org\x00\x00\x01\x00\x01"
for server in sys.argv[1:]:
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as asker:
        asker.settimeout(3)
        try:
            asker.sendto(QUESTION, (server, 53))
            if asker.recv(512)[:2] == QUESTION[:2]:
                print(server)
                break
        except OSError:
            pass
ASK
}

prepare() {
  export DEBIAN_FRONTEND=noninteractive
  case "$ID" in
    debian | ubuntu)
      apt-get update -qq
      install_packages ca-certificates curl iproute2 procps python3 dbus
      install_packages polkitd pkexec || install_packages policykit-1
      ;;
    fedora) install_packages util-linux polkit dbus-daemon iproute procps-ng python3 curl diffutils ;;
    arch)
      pacman -Sy --noconfirm > /dev/null
      install_packages polkit dbus iproute2 procps-ng python curl diffutils
      ;;
  esac
  # Fedora leaves it out of its image, and its brother understands the same words.
  has su || ln -s "$(command -v runuser)" /usr/local/bin/su
  server=$(find_name_server)
  has_systemd || echo "nameserver $server" > /etc/resolv.conf
  for name in tester refused alone; do useradd --create-home --shell /bin/bash "$name"; done

  # There is nobody who could type a password. One user gets the rights at once, one never, and nobody can ask the third.
  mkdir -p /etc/polkit-1/rules.d /etc/polkit-1/localauthority/50-local.d
  cat > /etc/polkit-1/rules.d/50-onionhop-test.rules <<'RULES'
polkit.addRule(function (action, subject) {
    if (action.id != "org.freedesktop.policykit.exec") return polkit.Result.NOT_HANDLED;
    if (subject.user == "tester") return polkit.Result.YES;
    if (subject.user == "refused") return polkit.Result.NO;
    return polkit.Result.NOT_HANDLED;
});
RULES
  chmod a+rx /etc/polkit-1/rules.d
  # The same for the polkit of Ubuntu 22.04.
  for rule in "tester yes" "refused no"; do
    set -- $rule
    printf '[%s]\nIdentity=unix-user:%s\nAction=org.freedesktop.policykit.exec\nResultAny=%s\nResultInactive=%s\nResultActive=%s\n' "$1" "$1" "$2" "$2" "$2" > "/etc/polkit-1/localauthority/50-local.d/$1.pkla"
  done
  if has_systemd; then
    systemctl restart polkit || journalctl -u polkit -n 20 --no-pager -o cat | hide
    install_packages nftables squashfuse squashfs-tools fuse3
    umount /etc/resolv.conf
    ln -sf /run/systemd/resolve/stub-resolv.conf /etc/resolv.conf
    systemctl restart systemd-resolved
    resolvectl dns eth0 "$server"
    resolvectl domain eth0 home.example
    ufw default deny incoming
    ufw --force enable
  else
    dbus-uuidgen --ensure
    mkdir -p /run/dbus
    dbus-daemon --system --fork
    polkitd=$(ls /usr/lib/polkit-1/polkitd /usr/libexec/polkitd /usr/lib/policykit-1/polkitd 2> /dev/null | head -1)
    "$polkitd" --no-debug > /tmp/polkitd.txt 2>&1 &
  fi
  for _ in $(seq 30); do su tester -c "pkexec /bin/true" 2> /dev/null && break; sleep 1; done
  su tester -c "pkexec /usr/bin/id -u"
}

# What ufw and firewalld come down to: nothing comes in but answers. The tunnel has to work behind it (#97).
drop_incoming() {
  if has_systemd; then return; fi
  if [ "$ID" = fedora ]; then
    # The real one, because nearly every computer with Fedora has it.
    install_packages firewalld
    firewalld --nofork --nopid > /tmp/firewalld.txt 2>&1 &
    for _ in $(seq 40); do firewall-cmd --state > /dev/null 2>&1 && break; sleep 0.5; done
    say "      firewalld: $(firewall-cmd --state 2>&1), $(firewall-cmd --set-default-zone=drop 2>&1)"
  elif has nft; then
    nft -f - <<'RULES'
table inet others {
  chain in {
    type filter hook input priority 0; policy drop;
    iif lo accept
    ct state established,related accept
    icmpv6 type { nd-router-advert, nd-neighbor-solicit, nd-neighbor-advert } accept
  }
}
RULES
  else
    for tool in iptables ip6tables; do
      "$tool" -A INPUT -i lo -j ACCEPT
      "$tool" -A INPUT -m conntrack --ctstate ESTABLISHED,RELATED -j ACCEPT
      [ "$tool" = iptables ] || ip6tables -A INPUT -p ipv6-icmp -j ACCEPT
      "$tool" -P INPUT DROP
    done
  fi
}

# Everything that a tunnel or a block could change.
rules_and_routes() {
  ip -4 rule; ip -6 rule
  { ip -4 route show table all; ip -6 route show table all; } | sed -E 's/ expires [0-9]+sec//' | sort
  ip -brief link | grep -v '^lo' | awk '{print $1}'
  cat /etc/resolv.conf
  if has_systemd; then resolvectl dns; resolvectl domain; fi
}
firewall() {
  if has nft; then nft list ruleset | sed -E 's/counter packets [0-9]+ bytes [0-9]+/counter/'; fi
  if has iptables; then { iptables-save; ip6tables-save; } | sed -E '/^#/d; s/\[[0-9]+:[0-9]+\]//'; fi
}
state() { { rules_and_routes; firewall; } 2> /dev/null; }
as_before() { # as_before <when>
  state > /tmp/now.txt
  check "$1 everything is as before" "" "$(diff /tmp/before.txt /tmp/now.txt | head -12)"
  check "$1 no note is left" "" "$(ls "$block" /run/onionhop/helper/journal.txt 2> /dev/null)"
}

now() { date +%s%3N; }
moment() { echo "$(now) $*" >> /shared/times.txt; }
# Those that live. What has ended keeps its number here, because nobody in these containers takes it away.
pids() { ps -eo pid=,stat=,comm= | awk -v name="$1" '$2 !~ /^Z/ && $3 == name { print $1 }'; }
runs() { pids "$1" | wc -l; }
living() { say "      programs that run: $(for name in OnionHopV3.Cli OnionHopHelper OnionHopWatch sing-box tor nft; do echo -n "$(runs "$name") $name, "; done)"; }
within() { # within <seconds> <what> <command...>
  local limit=$1 what=$2 began; shift 2
  began=$(now)
  until "$@"; do
    if [ $(($(now) - began)) -gt $((limit * 1000)) ]; then say "WRONG $what: not within $limit s"; living; told; return 1; fi
    sleep 0.05
  done
  say "ok    $what: after $(($(now) - began)) ms"
}

# The prompt of the command line. The orders come through a pipe.
open_app() { # open_app <user>
  rm -f /tmp/orders
  mkfifo -m 666 /tmp/orders
  : > "$out"; : > "$err"
  chmod 666 "$out" "$err"
  su "$1" -c "cd && exec '$place/OnionHopV3.Cli'" < /tmp/orders > "$out" 2> "$err" &
  exec 3> /tmp/orders
  ask "json on"
  ask "logs on"
}
ask() { from=$(wc -l < "$out"); echo "$1" >&3; }
said() { tail -n "+$((from + 1))" "$out" | grep -q "$1"; }
close_app() { ask quit; exec 3>&-; wait_for_app; }
wait_for_app() { for _ in $(seq 300); do [ "$(runs OnionHopV3.Cli)" = 0 ] && return; sleep 0.1; done; say "WRONG the command line does not end"; pkill -9 -x OnionHopV3.Cli; }

is_connected() { said '"connected":true'; }
is_over() { tail -n 1 "$out" | grep -q '"connected":false,"status":"Disconnected"' && [ ! -e "$block" ]; }
# The note alone proves nothing.
has_block() {
  [ -e "$block" ] || return 1
  if has nft; then nft list table inet onionhop_block; else iptables -S ONIONHOP_BLOCK && ip6tables -S ONIONHOP_BLOCK; fi > /dev/null 2>&1
}
has_closed_names() { if has nft; then nft list table inet onionhop_names; else iptables -S OUTPUT | grep ONIONHOP_NAMES; fi > /dev/null 2>&1; }
lose_rules_for_routes() {
  local number version
  for number in $(seq 7710 7730); do
    for version in -4 -6; do while ip "$version" rule del pref "$number" 2> /dev/null; do :; done; done
  done
}
no_tunnel() { [ "$(runs OnionHopHelper)$(runs OnionHopWatch)$(runs sing-box)$(runs nft)" = 0000 ] && ! ip link show OnionHop > /dev/null 2>&1; }
no_rules() { no_tunnel && rules_and_routes 2> /dev/null | diff -q /tmp/routes-before.txt - > /dev/null; }
in_tor() { curl -s --max-time 40 --retry 3 --retry-all-errors https://check.torproject.org/api/ip | grep -o '"IsTor":[a-z]*'; }

connect() { # connect <when> [options]
  ask "connect --mode tun --smart off ${2:-}"
  within 60 "$1 the block stands" has_block || return 1
  sleep 0.1
  moment in "$1"
  [ "$1" != "the first time" ] || while_tor_connects
  within 180 "$1 it is connected" is_connected || return 1
  check "$1 a program without any settings is in Tor" '"IsTor":true' "$(in_tor)"
}

# Why nothing connects. Everything after that would only wait in vain.
give_up() {
  say "      Said last:" "$(tail -n 60 "$err" | cut -c1-260)"
  say "      Routes:" "$(ip -4 rule; ip -4 route show table 77110)"
  say "      Programs:" "$(ps -eo stat=,egid=,user=,comm= | grep -E 'OnionHop|sing-box|tor$|lyrebird')"
  say "      A name:" "$(timeout 5 getent ahosts www.torproject.org | head -3)"
  close_app
  touch /shared/stop
  wait "$sender"
}

# As a browser that was open before.
while_tor_connects() {
  curl -s --max-time 3 http://192.0.2.77/ > /dev/null
  curl -s --max-time 3 http://onionhopcurl.example.com/ > /dev/null
  check "Tor is still connecting meanwhile" no "$(is_connected && echo yes || echo no)"
}

# A program that ties itself to the adapter, which the routes do not lead into the tunnel.
tied() { # tied <address> <port>
  python3 - "$@" <<'TIED'
import socket, sys
with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
    sender.setsockopt(socket.SOL_SOCKET, socket.SO_BINDTODEVICE, b"eth0")
    try:
        sender.sendto(b"tied to the adapter", (sys.argv[1], int(sys.argv[2])))
    except OSError:
        pass
TIED
}

disconnect() { # disconnect <when>
  moment out "$1, after the disconnect"
  ask disconnect
  within 60 "$1 it is disconnected" is_over
  as_before "$1, after the disconnect,"
}

# From another window, as somebody does it whose OnionHop is gone.
repair() {
  moment out "$1, after the repair"
  su tester -c "$place/OnionHopV3.Cli disconnect" > "$out" 2> "$err"
  check "$1 a new OnionHop lifts the block" 0 $?
  within 5 "$1 the helper for that has ended" no_tunnel
  as_before "$1, after the repair,"
}

# one_try <user> <options>: a connect that has to fail, with its words
one_try() { su "$1" -c "timeout 100 $place/OnionHopV3.Cli connect --mode tun --hold off ${2:-}" > "$out" 2> "$err" < /dev/null; echo $?; }
words() { grep -qF -- "$1" "$err" && echo yes || echo no; }

try() {
  cat > /shared/marks.txt <<'MARKS'
never 192.0.2.77 a browser while Tor connects
never onionhopcurl a name for it
never 192.0.2.54 a program tied to the adapter, with the block
never 192.0.2.53 a question for a name, tied to the adapter, without the block
known 192.0.2.55 a program tied to the adapter, without the block
MARKS
  moment out "before the first tunnel"
  su tester -c "CI=1 ONIONHOP_DISPOSABLE_MACHINE=1 python3 /ci/tunnel-sender.py /shared/stop" &
  sender=$!
  sleep 3
  say "      $PRETTY_NAME, names by $(readlink /etc/resolv.conf || echo a plain file)"

  if ! has nft && ! has iptables; then
    say "== Without nftables and iptables"
    state > /tmp/before.txt
    check "a connect ends with 1" 1 "$(one_try tester)"
    check "and says what to do" yes "$(words "Install the package nftables, or add --block off")"
    as_before "afterwards"
    if [ "$ID" = debian ]; then install_packages iptables; else install_packages nftables; fi
  fi
  drop_incoming
  state > /tmp/before.txt
  rules_and_routes > /tmp/routes-before.txt 2> /dev/null
  say "      nft: $(has nft && echo yes || echo no), iptables: $(has iptables && iptables --version || echo no)"

  say "== The question for the password"
  check "without a desktop a connect ends with 1" 1 "$(one_try alone)"
  check "and says what to type" yes "$(words "Start this with sudo")"
  check "refused: it ends with 1" 1 "$(one_try refused)"
  check "and says that it was refused" yes "$(words "they were refused")"
  as_before "after both"

  if ! has_systemd; then
    say "== In a container where root may not look at other programs"
    setpriv --bounding-set -sys_ptrace timeout 100 "$place/OnionHopV3.Cli" connect --mode tun --hold off > "$out" 2> "$err" < /dev/null
    check "a connect ends with 1" 1 $?
    check "and says what the container needs" yes "$(words "--cap-add SYS_PTRACE")"
    within 5 "and the helper has ended" no_tunnel
    as_before "afterwards"
  fi

  say "== As a normal user"
  if has_systemd; then mount_like_appimage; fi
  open_app tester
  connect "the first time" || { give_up; return; }
  helper=$(pids OnionHopHelper)
  check "the programs lie where only root can write" "root 755 root 755" "$(cd /var/lib/onionhop/core/* && echo $(stat -c '%U %a' OnionHopHelper sing-box))"
  check "nothing is left of the copy for root" 0 "$(find ~tester -name 'helper-*' | wc -l)"
  check "the tunnel program has its sign" 77110 "$(ps -o egid= -p "$(pids sing-box)" | tr -d ' ')"
  check "only the tunnel runs as root" tester "$(ps -o user= -p "$(pids tor)")"
  tied 192.0.2.54 9
  su alone -c "/unpacked/OnionHopV3.Cli disconnect" > /tmp/other.txt 2>&1 < /dev/null
  check "another user can end nothing of it and is not asked for a password" 0 $?
  if has nft; then
    nft delete table inet onionhop_block
    within 2 "somebody takes the block away: it comes back" has_block
  fi
  if [ "$ID" = fedora ]; then
    check "the firewall of the system starts anew" success "$(firewall-cmd --reload 2>&1)"
    check "and the block still stands" yes "$(has_block && echo yes || echo no)"
    check "and it is still in Tor" '"IsTor":true' "$(in_tor)"
  fi
  ask newnym
  sleep 3
  check "after a new identity it is still in Tor" '"IsTor":true' "$(in_tor)"
  core=$(pids sing-box)
  pkill -9 -x sing-box
  within 60 "the tunnel program is killed: the tunnel comes back" tunnel_is_back
  check "and is still in Tor" '"IsTor":true' "$(in_tor)"
  core=$(pids sing-box)
  lose_rules_for_routes
  within 60 "another program removes the rules for the routes: the tunnel comes back" tunnel_is_back
  check "and is still in Tor" '"IsTor":true' "$(in_tor)"
  from=$(wc -l < "$out")
  pkill -9 -x tor
  within 120 "Tor is killed: it connects again" is_connected
  check "and is still in Tor" '"IsTor":true' "$(in_tor)"
  check "the block stands all the time" yes "$(has_block && echo yes || echo no)"
  disconnect "the first time"

  connect "the second time"
  check "nobody is asked a second time" "$helper" "$(pids OnionHopHelper)"
  pkill -9 -x OnionHopV3.Cli
  within 5 "the app is killed: tunnel, helper, rules and routes are gone" no_rules
  check "the block stays" yes "$(has_block && echo yes || echo no)"
  exec 3>&-
  sleep 5
  repair "the app was killed:"

  open_app tester
  connect "the third time"
  pkill -9 -x OnionHopHelper
  within 5 "the helper is killed: tunnel, rules and routes are gone" no_rules
  check "the block stays" yes "$(has_block && echo yes || echo no)"
  sleep 5
  disconnect "the helper was killed:"

  connect "the fourth time"
  pkill -9 -x 'OnionHopV3.Cli|OnionHopWatch|OnionHopHelper|sing-box'
  exec 3>&-
  sleep 5
  check "all are killed: the block stays" yes "$(has_block && echo yes || echo no)"
  repair "all were killed:"

  say "== Without the block"
  open_app tester
  connect_without_block "the first time"
  check "there is no block" no "$(has_block && echo yes || echo no)"
  if has nft; then nft delete table inet onionhop_names; else iptables -D OUTPUT -j ONIONHOP_NAMES; fi
  within 15 "another program empties the firewall: names are closed again" has_closed_names
  tied 192.0.2.53 53
  tied 192.0.2.55 9
  disconnect "without the block"
  # Nothing is repaired here, so only the watcher can have opened the names again.
  killed_without_block OnionHopHelper
  ask disconnect
  killed_without_block OnionHopV3.Cli
  exec 3>&-

  from_package
  as_a_service
  if has_systemd; then signed_names; fi
  if has nft; then some_apps; fi

  # Root would mount an AppImage itself.
  say "== As root"
  if has_systemd; then su tester -c "fusermount3 -u ~/mounted"; fi
  place=/unpacked
  for home in /root /home/tester; do
    HOME=$home timeout 240 "$place/OnionHopV3.Cli" connect --mode tun --smart off --hold off > "$out" 2> "$err" < /dev/null
    check "with the home folder $home it connects without a question" 0 $?
    within 5 "and the helper has ended" no_tunnel
    as_before "afterwards"
  done
  check "the files belong to the user again" "" "$(find /home/tester ! -user tester | head -5)"
  in_a_hurry
  if has_systemd; then with_networkd; without_ipv6; fi

  touch /shared/stop
  wait "$sender"
}

connect_without_block() { # connect_without_block <when>
  ask "connect --mode tun --smart off --block off"
  within 180 "$1 it is connected" is_connected || return 1
  sleep 1
  moment in "without the block, $1"
  check "$1 a program without any settings is in Tor" '"IsTor":true' "$(in_tor)"
}
killed_without_block() { # killed_without_block <process>
  connect_without_block "before $1 is killed" || return
  moment out "without the block, $1 is killed"
  pkill -9 -x "$1"
  within 5 "$1 is killed: tunnel, helper, rules and routes are gone" no_rules
  as_before "$1 was killed:"
}

# systemd ends a service by telling all of its programs at once, and elsewhere people do the same by hand.
as_a_service() {
  # Root cannot look into a mounted AppImage of somebody else.
  local line=(/unpacked/OnionHopV3.Cli connect --mode tun --smart off --json)
  say "== As a service"
  : > "$out"; : > "$err"; from=0
  if has_systemd; then
    systemd-run --quiet --unit onionhop-test --setenv HOME=/root -p "StandardOutput=file:$out" -p "StandardError=file:$err" "${line[@]}"
  else
    HOME=/root "${line[@]}" > "$out" 2> "$err" < /dev/null &
  fi
  within 180 "it is connected" is_connected
  check "the block stands" yes "$(has_block && echo yes || echo no)"
  moment in "as a service"
  check "a program without any settings is in Tor" '"IsTor":true' "$(in_tor)"
  moment out "the service is stopped"
  if has_systemd; then systemctl stop onionhop-test; else pkill -TERM -x 'OnionHopV3.Cli|OnionHopHelper|OnionHopWatch|sing-box|tor'; fi
  within 20 "the service is stopped: all of it has ended" no_tunnel
  wait_for_app
  as_before "the service was stopped:"
}

# Ctrl+C twice, as root in the home folder of a user.
in_a_hurry() {
  : > "$out"; : > "$err"; from=0
  HOME=/home/tester "$place/OnionHopV3.Cli" connect --mode tun --smart off --block off --json > "$out" 2> "$err" < /dev/null &
  within 180 "once more as root: it is connected" is_connected
  local app; app=$(pids OnionHopV3.Cli)
  kill -TERM "$app"; kill -HUP "$app"
  wait_for_app
  check "it is told to end twice and ends at once" yes "$(words "OnionHop ends now")"
  within 5 "and the helper has ended" no_tunnel
  as_before "afterwards"
  check "the files belong to the user all the same" "" "$(find /home/tester ! -user tester | head -5)"
}

# It manages rules for routes itself, and an update of the system starts it anew. The log says how many of ours it has left.
with_networkd() {
  say "== Where systemd-networkd starts anew"
  ip link add other0 type dummy
  mkdir -p /etc/systemd/network
  printf '[Match]\nName=other0\n[Network]\nLinkLocalAddressing=no\n' > /etc/systemd/network/10-other.network
  systemctl restart systemd-networkd
  sleep 2
  state > /tmp/before.txt
  open_app tester
  connect "with systemd-networkd"
  systemctl restart systemd-networkd
  sleep 1
  say "      rules for the routes that it has left: $(ip -4 rule | grep -c '^77')"
  sleep 14
  check "a while later the rules are there" yes "$(ip -4 rule | grep -q '^7711' && echo yes || echo no)"
  check "and a program is in Tor" '"IsTor":true' "$(in_tor)"
  disconnect "with systemd-networkd"
  close_app
  systemctl stop systemd-networkd.socket systemd-networkd
  ip link delete other0
}

# As the last one, because the adapter does not get its address back.
without_ipv6() {
  say "== Where IPv6 is switched off"
  sysctl -q -w net.ipv6.conf.all.disable_ipv6=1 net.ipv6.conf.default.disable_ipv6=1
  state > /tmp/before.txt
  open_app tester
  connect "without IPv6"
  check "the tunnel program was refused its address of IPv6 first" yes "$(words Ipv6AddressRefused)"
  disconnect "without IPv6"
  close_app
}

# As a DEB or RPM package brings it: everything belongs to root already, and nothing is copied.
from_package() {
  local earlier=$place
  say "== From the folder of a package"
  rm -rf /var/lib/onionhop/core
  place=/usr/lib/onionhop
  cp -R /unpacked "$place"
  open_app tester
  connect "from a package"
  check "the helper runs from there" "$place/OnionHopHelper" "$(readlink "/proc/$(pids OnionHopHelper)/exe")"
  check "the tunnel program too" "$place/vpn/sing-box" "$(readlink "/proc/$(pids sing-box)/exe")"
  check "nothing is copied" "" "$(ls -d /var/lib/onionhop/core 2> /dev/null)"
  disconnect "from a package"
  close_app
  chmod o+w "$place/vpn"
  check "others can write there: a connect ends with 1" 1 "$(one_try tester)"
  check "and says so" yes "$(words "Others than root can write into $place/vpn")"
  as_before "afterwards"
  rm -rf "$place"
  place=$earlier
}

# Some systems accept only signed names. Nobody has signed the addresses that a tunnel makes up.
signed_names() {
  say "== Where only signed names count"
  mkdir -p /etc/systemd/resolved.conf.d
  printf '[Resolve]\nDNSSEC=yes\n' > /etc/systemd/resolved.conf.d/onionhop-test.conf
  systemctl restart systemd-resolved
  open_app tester
  connect "with signed names"
  disconnect "with signed names"
  close_app
  rm /etc/systemd/resolved.conf.d/onionhop-test.conf
  systemctl restart systemd-resolved
}

# The command line has no option for it, so a test connects here with the parts of the app.
some_apps() {
  say "== Some apps"
  moment out "some apps"
  mkdir -p /shared/tests
  cp -R /tests/. /shared/tests/
  cp -R /unpacked/OnionHopHelper /unpacked/vpn /shared/tests/
  cp "$(command -v curl)" /shared/TorCurl
  cp "$(command -v curl)" /shared/DirectCurl
  chmod -R a+rwX /shared/tests /shared/marks.txt
  su tester -c "cd && GITHUB_ACTIONS=true ONIONHOP_DISPOSABLE_MACHINE=1 ONIONHOP_REAL_TOR=/unpacked ONIONHOP_TUNNEL_LAB=/shared DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    timeout 400 /dotnet/dotnet /shared/tests/OnionHop.Tests.dll -noLogo -noColor -showLiveOutput -method '*RealLinuxTunnelTests*'" > "$out" 2> "$err" < /dev/null
  check "a chosen program is in Tor and the others are not" "Total: 1, Errors: 0, Failed: 0, Skipped: 0" "$(grep -o 'Total: .*Skipped: [0-9]*' "$out" | tail -1)"
  if ! grep -q 'Failed: 0' "$out"; then say "$(grep -v '^ *$' "$out" | tail -70 | cut -c1-300)"; fi
  within 5 "the helper has ended" no_tunnel
  as_before "afterwards"
}

tunnel_is_back() { [ "$(runs sing-box)" = 1 ] && [ "$(pids sing-box)" != "$core" ] && ip link show OnionHop > /dev/null 2>&1; }

# An AppImage is a folder that only its user can see. Not even root can look into it.
mount_like_appimage() {
  mksquashfs /unpacked /tmp/onionhop.squashfs -quiet -no-progress > /dev/null
  chmod a+r /tmp/onionhop.squashfs
  su tester -c "mkdir ~/mounted && squashfuse /tmp/onionhop.squashfs ~/mounted"
  check "root cannot look into the mounted folder" no "$(ls ~tester/mounted > /dev/null 2>&1 && echo yes || echo no)"
  place=/home/tester/mounted
}

"$1"
