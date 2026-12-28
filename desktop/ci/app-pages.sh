#!/usr/bin/env bash
# Uses every page of the real app on a virtual desktop as people do: bash ci/app-pages.sh
# It takes the program that app-linux.sh has built, starts the real Tor and changes the proxy of the desktop, so it runs only
# on a machine of GitHub. Never fails, because every failed run sends a mail: what came out is in app-result.txt.
set -uo pipefail
cd "$(dirname "$0")/.."

if [ "${GITHUB_ACTIONS:-}" != true ]; then
  echo "This changes the computer, so it runs only on GitHub."
  exit 0
fi

. ci/app-window.sh

if [ "${1:-}" != inside ]; then
  on_a_desktop app-pages.sh
  exit 0
fi

start_desktop

has() { [ "$(says_that "$1")" = yes ] || until_is "${2:-10}" yes says_that "$1"; } # has <what the page says> <seconds it may take>
use() { # A button is pressed, a line of a list is chosen, and a field gets the keyboard.
  timeout 30 python3 -W ignore ci/read-window.py "$id" "$1" 2> "$work/use.txt"
  check "'$1' can be used" 0 $?
  [ -s "$work/use.txt" ] && say "$(tail -1 "$work/use.txt" | sed 's/^/      /')"
  sleep 0.5
}
write() { timeout 20 xdotool search --onlyvisible --name '^OnionHop$' windowactivate --sync type --delay 40 "$1"; sleep 0.5; }
listens_at() { ss -ltnH | grep -c "127\.0\.0\.1:$1 "; }
is_tor() { curl -s --max-time 60 --retry 3 --retry-all-errors -x "$1" https://check.torproject.org/api/ip | jq -r .IsTor; }

# What must not stand in the log, in the report or in a file, because people post them in public. The answer names only the
# kind, because this result is public too.
unclean() { # unclean <file>
  grep -qP '(?<![\d.])(?!127\.|0\.)(\d{1,3}\.){3}\d{1,3}(?![\d.])' "$1" && echo "an address"
  grep -qiP '(?<![0-9a-z:])([0-9a-f]{1,4}:){3,}|::[0-9a-f]{1,4}:' "$1" && echo "an IPv6 address"
  grep -qiE '[0-9a-f]{40}|cert=|\$[0-9a-f]{8}' "$1" && echo "a fingerprint or a key"
  cut -d' ' -f2 "$work/pasted.txt" | grep -qFf - "$1" && echo "the address of a bridge"
  cut -d' ' -f3 "$work/pasted.txt" | cut -c1-12 | grep -qiFf - "$1" && echo "the fingerprint of a bridge"
  [ -n "${relay_name:-}" ] && grep -qwF "$relay_name" "$1" && echo "the chosen relay"
  grep -qF -e "$HOME" -e "$(hostname)" "$1" && echo "the user or the computer"
  return 0
}

say "== Every page opens"
before=$(mode)
rm -rf ~/.config/OnionHop-preview
open
until_is 40 yes visible
sleep 3
words=("Your traffic is not going through Tor" "Search all settings" "Country, relay or fingerprint" "Start scan" "Split tunneling: every app goes through Tor, past it, or nowhere\." "Search the log" "Where the bridges come from")
for page in 1 2 3 4 5 6 7; do
  press "ctrl+$page"
  has "${words[page - 1]}"
  check "page $page is there" yes "$(says_that "${words[page - 1]}")"
  picture "page-$page"
done
press ctrl+2
sleep 1
for part in Network Advanced; do use $part; picture "page-2-$part"; done
check "the last part of the settings is there" yes "$(says_that 'One exit relay')"
press ctrl+7
sleep 1
use "Licences"
has 'Avalonia'
picture page-7-licences
use "$(says | grep -m1 -xE 'Tor [0-9.]+')"
has '.*the license for Tor,'
check "a licence can be read without the internet" yes "$(says_that '.*the license for Tor,')"
press Escape
press Escape

say "== A rule for an app and one for a website"
press ctrl+5
use "Some apps"
has 'No app has a rule yet\.'
check "with some apps the page says that there is none yet" yes "$(says_that 'No app has a rule yet\.')"
use "Add an app"
has 'Choose a program file'
sleep 1
picture apps-add
write "firefox-ci"
use "Add firefox-ci by its name"
has 'firefox-ci: Blocked'
use "firefox-ci: Blocked"
use "Websites: No rules"
has 'No website has a rule yet\.'
use "Add a website"
write "example.org"
use "Add as Direct"
has 'example\.org: Direct'
picture apps-websites
press Escape
has 'Websites: 1 rule'
check "both are saved" "1 1" "$(grep -c '"blocked name:firefox-ci"' "$choices") $(grep -c '"direct domain:example.org"' "$choices")"
picture apps-rules
use "Only your browser"
has 'The rules for apps and websites have no effect in this mode\.'
check "with only the browser the page says that they have no effect" yes "$(says_that 'The rules for apps and websites have no effect in this mode\.')"

say "== A pasted public bridge is tested and used"
# From the public list in the repository. No line of it is ever printed.
grep '^obfs4 ' data/bridges/obfs4.txt | awk 'NR % 6 == 1' | head -10 > "$work/pasted.txt"
press ctrl+4
sleep 1
use "Add bridges"
has 'Paste your bridge lines'
xclip -selection clipboard < "$work/pasted.txt" > /dev/null 2>&1
press ctrl+v
has '10 bridges found\.'
check "all pasted lines are bridges" yes "$(says_that '10 bridges found\.')"
use "Add"
has '10 bridges chosen'
check "they are in the list and chosen" yes "$(says_that '10 bridges chosen')"
use "Test"
has 'Tested: 10 of 10\. Answers: [0-9]+\.' 150
say "      $(says | grep -m1 '^Tested: ')"
check "some of them answer" yes "$(says_that 'Tested: 10 of 10\. Answers: [1-9][0-9]*\.')"
picture bridges-tested
use "Use only these"
has 'Only 10 bridges are used now\.'
check "only they are used" "yes 1" "$(says_that 'Only 10 bridges are used now\.') $(grep -c '"bridges.use": "own"' "$choices")"
press ctrl+Return
until_is 240 "'manual'" mode
check "with them it connects" "'manual' 1" "$(mode) $(tors)"
press ctrl+1
press ctrl+4
has 'in use' 20
check "the page marks the one that is in use" yes "$(says_that 'in use')"
picture bridges-in-use
press ctrl+1
has 'Bridge: obfs4'
check "Home names it too" "yes yes" "$(says_that 'Bridge: obfs4') $(says_that 'Bridges: Only your bridges')"
check "a page through Tor says so" true "$(is_tor socks5h://127.0.0.1:9050)"

say "== A setting changed while connected counts"
at_ports() { echo "$(listens_at 9050) $(listens_at 9150) $(mode)"; }
press ctrl+2
sleep 1
use "Network"
use "SOCKS port"
press ctrl+a
write 9150
press Return
until_is 90 "0 1 'manual'" at_ports
check "Tor listens at the new port and not at the old one" "0 1 'manual'" "$(at_ports)"
until_is 60 9150 proxy_port socks
check "the desktop has it too" 9150 "$(proxy_port socks)"
check "a page through it says so" true "$(is_tor socks5h://127.0.0.1:9150)"
picture settings-other-port
use "Back to: 9050"
until_is 90 "1 0 'manual'" at_ports
check "and back" "1 0 'manual' true" "$(at_ports) $(is_tor socks5h://127.0.0.1:9050)"
use "HTTP port"
press ctrl+a
write 9180
press Return
until_is 60 9180 proxy_port http
check "another HTTP port reaches the desktop, and a page comes through it" "9180 true" "$(proxy_port http) $(is_tor http://127.0.0.1:9180)"
use "Back to: 9080"
until_is 60 9080 proxy_port http
check "and back again" "9080 true" "$(proxy_port http) $(is_tor http://127.0.0.1:9080)"
use "System proxy"
until_is 15 "$before" mode
check "without the system proxy the desktop has the old one, and Tor goes on" "$before 1" "$(mode) $(tors)"
use "System proxy"
until_is 15 "'manual'" mode
check "and with it again" "'manual' 1" "$(mode) $(tors)"

say "== A chosen exit relay arrives"
press ctrl+3
sleep 1
use "Country, relay or fingerprint"
write germ
has 'Any relay in Germany' 60
relay_name=$(says --lines | grep -xA1 'Any relay in Germany' | tail -1)
use "$relay_name"
check "the relay is saved" 1 "$(grep -cE '"route.exitRelay": "[0-9A-F]{40}"' "$choices")"
picture relays-chosen
press ctrl+1
at_relay() { case "$(says --tip 'Exit: Germany')" in "$relay_name."*) echo yes ;; esac; }
until_is 90 yes at_relay
check "the exit is this relay" yes "$(at_relay)"
check "and pages see an address in its country" Germany "$(country "$(through_tor https://check.torproject.org/api/ip | jq -r .IP)")"
picture home-chosen-relay

say "== The log fills, and the report is clean"
press ctrl+6
has '.*OnionHop: .*'
use "Search the log"
write "Bootstrapped 100"
has '.*Bootstrapped 100%.*'
check "the log has what Tor says, and the search finds it" "yes no" "$(says_that '.*Bootstrapped 100%.*') $(says_that '.*The system proxy is on')"
picture logs-found
press ctrl+a
write "The system proxy is"
has '.*OnionHop: The system proxy is on'
check "and what OnionHop has done" "yes yes" "$(says_that '.*OnionHop: The system proxy is off') $(says_that '.*OnionHop: The system proxy is on')"
use "Clear the search"
picture logs
use "Copy report"
has 'Exactly this text is copied\..*'
says --text 'OnionHop 3.' > "$work/report.txt"
check "the report is there" yes "$([ "$(wc -c < "$work/report.txt")" -gt 500 ] && echo yes)"
use "Copy"
first_words() { timeout 10 xclip -selection clipboard -o 2> /dev/null | head -c 11; }
until_is 10 "OnionHop 3." first_words
one_line() { tr -s '[:space:]' ' ' | sed 's/^ //; s/ $//'; }
check "exactly this text is copied" "$(one_line < "$work/report.txt" | sha256sum)" "$(timeout 10 xclip -selection clipboard -o | one_line | sha256sum)"
check "the report is clean" "" "$(unclean "$work/report.txt")"
picture report
[ -z "$(unclean "$work/report.txt")" ] && say "$(sed 's/^/      /' "$work/report.txt")"
press Escape
press ctrl+Return
has '.*OnionHop: Disconnected' 30
check "the page goes on with the end" yes "$(says_that '.*OnionHop: Disconnected')"
until_is 20 0 tors
check "disconnected, the proxy is as before" "$before 0" "$(mode) $(tors)"
picture logs-end

# The window of the system asks where to.
file="$work/exported-log.txt"
use "Export"
asks_where() { [ "$(xdotool getactivewindow getwindowname 2> /dev/null)" = OnionHop ] && echo no || echo yes; }
until_is 20 yes asks_where
sleep 2
picture logs-export
xdotool key ctrl+a
xdotool type --delay 40 "$file"
xdotool key Return
is_written() { [ -s "$file" ] && echo yes || echo no; }
until_is 15 yes is_written
check "the whole log is in the file" "1 1" "$(grep -c -m1 'OnionHop: Connected' "$file") $(grep -c -m1 'Bootstrapped 100%' "$file")"
check "and it is clean" "" "$([ -e "$file" ] && unclean "$file")"
picture logs-exported
press ctrl+1
has 'Your traffic is not going through Tor'
check "after the window of the system the keys belong to the page again" yes "$(says_that 'Your traffic is not going through Tor')"
picture home-after-all
timeout 40 "$app" --shutdown-existing > /dev/null 2>&1
ends_with 0 "--shutdown-existing after all pages"
report=~/.config/OnionHop-preview/crash-report.txt
check "nothing has crashed" no "$([ -e "$report" ] && echo yes || echo no)"
[ -e "$report" ] && say "$(sed 's/^/      /' "$report")"
[ -e "$work/failed" ] && [ -s "$work/app.txt" ] && say "$(tail -20 "$work/app.txt" | sed 's/^/      /')"

if [ -e "$work/failed" ]; then say "RED: the pages"; else say "GREEN: the pages"; fi
