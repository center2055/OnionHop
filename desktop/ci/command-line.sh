#!/usr/bin/env bash
# Tries the command line as people use it: bash ci/command-line.sh
# It starts the real Tor and, on Linux, makes a user and a service. So it runs only on a machine of GitHub.
# Never fails, because every failed run sends a mail: what came out is in command-line-result.txt, which the workflow puts
# into the summary of the run. Addresses are taken out of everything that is printed.
set -uo pipefail
cd "$(dirname "$0")/.."

if [ "${GITHUB_ACTIONS:-}" != true ]; then
  echo "This changes the computer, so it runs only on GitHub."
  exit 0
fi

result="$PWD/artifacts/command-line-result.txt"
work=$(mktemp -d)
mkdir -p artifacts
: > "$result"
failed=0

say() { printf '%s\n' "$@" | hide | tee -a "$result"; }
hide() { sed -E 's/\b(127\.[0-9.]+)\b/<\1>/g; s/(^|[^<0-9.])([0-9]{1,3}\.){3}[0-9]{1,3}/\1[ip]/g; s/<(127\.[0-9.]+)>/\1/g; s/([0-9a-fA-F]{1,4}:){2,}[0-9a-fA-F:]+/[ip]/g'; }

# check <what it should be> <expected> <what came out>
check() {
  if [ "$2" = "$3" ]; then say "ok    $1"; else say "WRONG $1: expected '$2', got '$3'"; failed=1; fi
}

finish() {
  if [ "$failed" = 0 ]; then say GREEN; else say RED; fi
  exit 0
}

case "$(uname -s)-$(uname -m)" in
  Linux-x86_64) system=linux-x64 ;;
  Linux-aarch64) system=linux-arm64 ;;
  *) system=win-x64 ;;
esac

if ! dotnet build tools/OnionHop.Fetch -c Release -v quiet --nologo; then failed=1; say "The build failed."; finish; fi
if ! dotnet artifacts/bin/OnionHop.Fetch/release/OnionHop.Fetch.dll fetch "$system" "$work/package"; then
  failed=1; say "The programs could not be fetched."; finish
fi

folder="$work/onionhop"
if ! dotnet publish src/OnionHop.Cli -c Release -r "$system" --self-contained -v quiet --nologo -o "$folder"; then
  failed=1; say "The publish failed."; finish
fi
cp -R "$work/package/tor" "$folder/"
cli="$folder/OnionHopV3.Cli"
[ "$system" = win-x64 ] && cli="$cli.exe"

code() { "$@" > "$work/out.txt" 2> "$work/err.txt" < /dev/null; echo $?; }
tors() { if [ "$system" = win-x64 ]; then tasklist //FI "IMAGENAME eq tor.exe" | grep -c "tor.exe"; else pgrep -xc tor; fi; }
until_seen() { for _ in $(seq "$3"); do grep -q "$1" "$2" 2>/dev/null && return 0; sleep 1; done; return 1; }

say "== Without a connection"
check "version ends with 0" 0 "$(code "$cli" version)"
say "      $(head -1 "$work/out.txt")"
check "a wrong value ends with 2" 2 "$(code "$cli" connect --mode vpn)"
check "an unknown command ends with 2" 2 "$(code "$cli" nonsense)"
check "status of another window ends with 1" 1 "$(code "$cli" status)"
check "a prompt without input ends with 0" 0 "$(code "$cli")"
check "with json on, everything in the output is JSON" 0 "$("$cli" <<< $'json on\nversion\nhelp\nstatus' 2> /dev/null | jq -es 'all(type == "object")' > /dev/null; echo $?)"

say "== From a script, with the real Tor"
script='connect --proxy-scope local --smart off
status
json on
status
disconnect
status
quit'
timeout 240 "$cli" <<< "$script" > "$work/out.txt" 2> "$work/err.txt"
check "the script ends with 0" 0 $?
check "it was connected" 1 "$(grep -c '"connected":true' "$work/out.txt")"
check "and then not any more" 1 "$(grep -c '"connected":false,"status":"Disconnected"' <(tail -1 "$work/out.txt"))"
check "no Tor is left" 0 "$(tors)"
say "      $(grep -a "Connected via" "$work/out.txt" | head -1)"
[ -s "$work/err.txt" ] && say "$(head -20 "$work/err.txt" | sed 's/^/      /')"

if [ "$system" = win-x64 ]; then
  proxy() { powershell -NoProfile -Command "(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings').ProxyEnable"; }
  before=$(proxy)
  ( echo "connect"; for _ in $(seq 120); do grep -q "Connected via" "$work/out.txt" && break; sleep 1; done; sleep 3; proxy > "$work/during.txt"; tors > "$work/tors.txt"; echo quit ) \
    | timeout 240 "$cli" > "$work/out.txt" 2> "$work/err.txt"
  check "a connect with the proxy of the system ends with 0" 0 "${PIPESTATUS[1]}"
  check "the proxy was set meanwhile" 1 "$(tr -d '\r' < "$work/during.txt")"
  check "and is as before" "$before" "$(proxy)"
  check "one Tor ran meanwhile" 1 "$(cat "$work/tors.txt")"
  check "no Tor is left" 0 "$(tors)"
  finish
fi

say "== Signals"
signal() { # signal <name> <expected code> <text to wait for> <options...>
  local name=$1 expected=$2 text=$3; shift 3
  : > "$work/out.txt"
  # Bash lets a program in the background ignore Ctrl+C and Ctrl+\, so that is taken back first.
  python3 -c 'import os, signal, sys; [signal.signal(s, signal.SIG_DFL) for s in (signal.SIGINT, signal.SIGQUIT)]; os.execv(sys.argv[1], sys.argv[1:])' "$cli" "$@" \
    > "$work/out.txt" 2> "$work/err.txt" < /dev/null &
  local id=$! began
  if ! until_seen "$text" "$work/out.txt" 150; then say "WRONG never seen: $text"; tail -5 "$work/err.txt" | hide | tee -a "$result"; failed=1; fi
  if [ "$text" = "Press Ctrl+C" ]; then
    check "one Tor runs" 1 "$(tors)"
    check "a page through Tor says so" true "$(curl -s --max-time 60 --retry 3 --retry-all-errors --socks5-hostname 127.0.0.1:9050 https://check.torproject.org/api/ip | jq -r .IsTor)"
  fi
  began=$SECONDS
  kill "-$name" $id
  wait $id
  check "$name after '$text' ends with $expected" "$expected" $?
  say "      after $((SECONDS - began)) s"
  check "no Tor is left" 0 "$(tors)"
}
signal TERM 0 "Press Ctrl+C" connect --proxy-scope local --smart off
signal INT 0 "Press Ctrl+C" connect --proxy-scope local --smart off
signal QUIT 0 "Press Ctrl+C" connect --proxy-scope local --smart off
signal HUP 0 "Press Ctrl+C" connect --proxy-scope local --smart off
signal TERM 130 "\[1/" connect --proxy-scope local --smart off

say "== Without libicu"
docker run --rm -v "$folder:/onionhop:ro" debian:stable-slim sh -c 'ls /usr/lib/*/libicu* 2>/dev/null | wc -l; /onionhop/OnionHopV3.Cli version' > "$work/out.txt" 2> "$work/err.txt"
check "it starts in a small Debian" 0 $?
check "which has no libicu" 0 "$(head -1 "$work/out.txt")"

say "== As the service in the README"
sudo mkdir -p /opt/onionhop
sudo cp -R "$folder/." /opt/onionhop/
sudo useradd --system --create-home --home-dir /var/lib/onionhop onionhop
service() { # service <options of connect>
  sudo tee /etc/systemd/system/onionhop.service > /dev/null <<UNIT
[Unit]
Description=OnionHop
[Service]
User=onionhop
ExecStart=/opt/onionhop/OnionHopV3.Cli connect $1
KillMode=mixed
TimeoutStopSec=30
Restart=on-failure
RestartPreventExitStatus=2
RestartSec=5
UNIT
  sudo systemctl daemon-reload
}
shown() { systemctl show onionhop -p "$1" --value; }
log() { sudo journalctl -u onionhop --no-pager -o cat; }

service "--proxy-scope local --smart off"
sudo systemctl start onionhop
for _ in $(seq 150); do log | grep -q "Press Ctrl+C" && break; sleep 1; done
check "the service connects" active "$(shown ActiveState)"
sudo systemctl stop onionhop
check "a stop ends it with 0" 0 "$(shown ExecMainStatus)"
check "systemd did not have to kill it" success "$(shown Result)"
check "the last word is" "Disconnected." "$(log | grep -v -i "systemd\|onionhop.service\|Consumed" | tail -1)"
check "no Tor is left" 0 "$(tors)"
say "$(log | tail -15 | sed 's/^/      /')"

service "--mode vpn"
sudo systemctl start onionhop
sleep 12
check "after a typing mistake it is not started again" "failed 2 0" "$(shown ActiveState) $(shown ExecMainStatus) $(shown NRestarts)"

say "== With the proxy of the system, without a session of a desktop"
# Whether it can be set depends on the tools of GNOME that the machine has, so both are right. What it says must be true.
mode() { gsettings get org.gnome.system.proxy mode 2> /dev/null || echo "no such setting"; }
before=$(mode)
say "      before: $before"
: > "$work/out.txt"
"$cli" connect --smart off > "$work/out.txt" 2> "$work/err.txt" < /dev/null &
id=$!
for _ in $(seq 150); do grep -q "Press Ctrl+C" "$work/out.txt" && break; kill -0 $id 2> /dev/null || break; sleep 1; done
if kill -0 $id 2> /dev/null; then
  check "it says that it is connected, and the proxy is set" "'manual'" "$(mode)"
  kill -TERM $id
  wait $id
  check "it ends with 0" 0 $?
  check "the proxy is as before" "$before" "$(mode)"
else
  wait $id
  check "it cannot be set, so it ends with 1" 1 $?
  check "and says why" 1 "$(grep -c "There is no desktop here" "$work/err.txt")"
fi
check "no Tor is left" 0 "$(tors)"
finish
