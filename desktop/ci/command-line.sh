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
bash ci/build-artihop.sh "$system" "$work/package" && cp -R "$work/package/artihop" "$folder/"
cli="$folder/OnionHopV3.Cli"
[ "$system" = win-x64 ] && cli="$cli.exe"

code() { "$@" > "$work/out.txt" 2> "$work/err.txt" < /dev/null; echo $?; }
tors() { if [ "$system" = win-x64 ]; then tasklist //FI "IMAGENAME eq tor.exe" | grep -c "tor.exe"; else pgrep -xc tor; fi; }
# Every program that belongs to OnionHop, so also one that Tor has started.
ours() {
  if [ "$system" = win-x64 ]; then tasklist //FO CSV //NH | grep -ciE '^"(tor|lyrebird|conjure-client|artihop|OnionHopV3\.Cli)\.exe"'
  else pgrep -xc 'tor|lyrebird|conjure-client|artihop|OnionHopV3\.Cli'; fi
}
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
check "and the JSON has the address of the exit" true "$(grep '"connected":true' "$work/out.txt" | jq '.ip | test("^[0-9a-f]+[.:]")')"
check "and then not any more" 1 "$(grep -c '"connected":false,"status":"Disconnected"' <(tail -1 "$work/out.txt"))"
check "none of its programs is left" 0 "$(ours)"
say "      $(grep -a "Connected via" "$work/out.txt" | head -1)"
[ -s "$work/err.txt" ] && say "$(head -20 "$work/err.txt" | sed 's/^/      /')"

say "== Only a try"
check "it ends with 0 when it is connected" 0 "$(code "$cli" connect --proxy-scope local --smart off --hold off)"
check "none of its programs is left" 0 "$(ours)"

# What must never stand in a log: relays, keys, hidden websites and addresses of others. The number of lines with one.
leaks() {
  sed -E 's/\b127(\.[0-9]{1,3}){3}//g' "$work/err.txt" |
    grep -cE '[0-9A-Fa-f]{40}|cert=[A-Za-z0-9+/]{20}|url=http|(^|[^0-9.])[1-9][0-9]{0,2}(\.[0-9]{1,3}){3}|([0-9A-Fa-f]{1,4}:){4}'
}
seen() { if grep -qaE "$1" "$work/out.txt"; then echo yes; else echo no; fi; }

# try <name> <options of connect...>: the prompt with the log on, a new route and other countries.
try() {
  local name=$1 began=$SECONDS; shift
  timeout 420 "$cli" > "$work/out.txt" 2> "$work/err.txt" <<< "logs on
connect --proxy-scope local --smart off $*
status
newnym
exit-country de
status
exit-country auto
update-bridges
disconnect
quit"
  check "$name: the prompt ends with 0" 0 $?
  check "$name: it connects" yes "$(seen '^Connected via')"
  check "$name: a new route" yes "$(seen '^New connections take another route now')"
  check "$name: another country" yes "$(seen '^New connections leave Tor in DE')"
  check "$name: and any country again" yes "$(seen '^New connections leave Tor in any country')"
  check "$name: new lists of bridges" yes "$(seen '^(New lists of bridges are here|The lists of bridges were loaded a moment ago)')"
  check "$name: disconnected at the end" yes "$(seen '^Disconnected\.')"
  check "$name: none of its programs is left" 0 "$(ours)"
  check "$name: no bridge and no address in the log" 0 "$(leaks)"
  say "      $((SECONDS - began)) s, $(grep -c '' "$work/err.txt") lines of the log, seen in Germany: $(seen 'Public IP.*\(DE\)')"
  say "      $(grep -a "^Connected via" "$work/out.txt" | head -1 | cut -d. -f1)"
  if [ "$(seen '^Connected via')" = no ] && [ "$(leaks)" = 0 ]; then say "$(tail -15 "$work/err.txt" | sed 's/^/      /')"; fi
}

say "== A new route and another country while connected"
try "direct"
try "obfs4" --bridges on --bridge-type obfs4
try "Snowflake" --bridges on --bridge-type snowflake
if [ -d "$folder/artihop" ]; then
  try "ArtiHop" --engine artihop
  check "ArtiHop: it names no exit" yes "$(seen '^ArtiHop does not tell where it comes out')"
else
  say "ArtiHop could not be built, so it was not tried."
fi

if [ "$system" = win-x64 ]; then
  say "== With the proxy of the system"
  proxy() { powershell -NoProfile -Command "(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings').ProxyEnable"; }
  before=$(proxy)
  : > "$work/out.txt"
  (
    echo connect
    until_seen "Connected via" "$work/out.txt" 180
    sleep 3
    proxy > "$work/during.txt"
    tors > "$work/tors.txt"
    echo "proxy off"
    until_seen "proxy of the system is off" "$work/out.txt" 20
    proxy > "$work/off.txt"
    echo "proxy on"
    until_seen "proxy of the system is on" "$work/out.txt" 20
    proxy > "$work/on.txt"
    echo quit
  ) \
    | timeout 240 "$cli" > "$work/out.txt" 2> "$work/err.txt"
  check "a connect with the proxy of the system ends with 0" 0 "${PIPESTATUS[1]}"
  check "the proxy was set meanwhile" 1 "$(tr -d '\r' < "$work/during.txt")"
  check "proxy off takes it away" 0 "$(tr -d '\r' < "$work/off.txt")"
  check "proxy on sets it again" 1 "$(tr -d '\r' < "$work/on.txt")"
  check "at the end it is as before" "$before" "$(proxy)"
  check "one Tor ran meanwhile" 1 "$(cat "$work/tors.txt")"
  check "none of its programs is left" 0 "$(ours)"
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
  check "none of its programs is left" 0 "$(ours)"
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
check "none of its programs is left" 0 "$(ours)"
say "$(log | tail -15 | sed 's/^/      /')"

service "--mode vpn"
sudo systemctl start onionhop
sleep 12
check "after a typing mistake it is not started again" "failed 2 0" "$(shown ActiveState) $(shown ExecMainStatus) $(shown NRestarts)"

say "== With the proxy of the system, without a session of a desktop"
# Whether it can be set depends on the tools of GNOME that the machine has. The connection stands in both cases (#89).
mode() { gsettings get org.gnome.system.proxy mode 2> /dev/null || echo "no such setting"; }
before=$(mode)
say "      before: $before"
: > "$work/out.txt"
"$cli" connect --smart off > "$work/out.txt" 2> "$work/err.txt" < /dev/null &
id=$!
until_seen "Press Ctrl+C" "$work/out.txt" 150
sleep 10
check "it stays connected" 0 "$(kill -0 $id 2> /dev/null; echo $?)"
if [ "$(mode)" = "'manual'" ]; then said=0; else said=1; fi
check "it says once that there is no desktop, if the proxy is not set" $said "$(grep -c "There is no desktop here" "$work/err.txt")"
check "a page through Tor says so" true "$(curl -s --max-time 60 --retry 3 --retry-all-errors --socks5-hostname 127.0.0.1:9050 https://check.torproject.org/api/ip | jq -r .IsTor)"
kill -TERM $id
wait $id
check "it ends with 0" 0 $?
check "the proxy is as before" "$before" "$(mode)"
check "none of its programs is left" 0 "$(ours)"
finish
