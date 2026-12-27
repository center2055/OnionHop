#!/usr/bin/env bash
# Uses the real app on a virtual desktop as people do: bash ci/app-linux.sh
# It starts the real Tor and changes the proxy of the desktop, so it runs only on a machine of GitHub.
# Never fails, because every failed run sends a mail: what came out is in app-result.txt, which the workflow puts into the
# summary of the run. Addresses are taken out of everything that is printed.
set -uo pipefail
cd "$(dirname "$0")/.."

if [ "${GITHUB_ACTIONS:-}" != true ]; then
  echo "This changes the computer, so it runs only on GitHub."
  exit 0
fi

export DISPLAY=:99 XDG_CURRENT_DESKTOP=GNOME LANG=C.UTF-8
shots="$PWD/artifacts/app-pictures"
result="$PWD/artifacts/app-result.txt"
folder="$PWD/artifacts/app"
app="$folder/OnionHopV3"
work=$(mktemp -d)

say() { printf '%s\n' "$@" | sed -E 's/\b(127\.[0-9.]+)\b/<\1>/g; s/(^|[^<0-9.])([0-9]{1,3}\.){3}[0-9]{1,3}/\1[ip]/g; s/<(127\.[0-9.]+)>/\1/g; s/([0-9a-fA-F]{1,4}:){2,}[0-9a-fA-F:]+/[ip]/g' | tee -a "$result"; }

# check <what it should be> <expected> <what came out>
check() { if [ "$2" = "$3" ]; then say "ok    $1"; else say "WRONG $1: expected '$2', got '$3'"; touch "$work/failed"; fi; }

if [ "${1:-}" != inside ]; then
  mkdir -p "$shots"
  : > "$result"
  if ! dotnet publish src/OnionHop.App -c Release -r linux-x64 --self-contained -v quiet --nologo -o "$folder" \
    || ! dotnet build ci/crash-on-request.cs -c Release -v quiet --nologo -o "$folder/../crash" \
    || ! dotnet run --project tools/OnionHop.Fetch -c Release -- fetch linux-x64 "$work/package"; then
    say "RED: the build failed."
    exit 0
  fi
  cp -R "$work/package/tor" "$folder/"
  Xvfb :99 -screen 0 1280x800x24 > /dev/null 2>&1 &
  sleep 2
  dbus-run-session -- bash ci/app-linux.sh inside
  exit 0
fi

# Everything from here on has a desktop of its own. The app only answers read-window.py if something for blind people is on.
openbox > /dev/null 2>&1 &
sleep 1
gdbus call --session --dest org.a11y.Bus --object-path /org/a11y/bus --method org.freedesktop.DBus.Properties.Set org.a11y.Status IsEnabled "<true>" > /dev/null

visible() { [ -n "$(xdotool search --onlyvisible --name '^OnionHop$' 2> /dev/null)" ] && echo yes || echo no; }
listed() { wmctrl -l | grep -c 'OnionHop$'; }
tors() { pgrep -xc tor; }
mode() { gsettings get org.gnome.system.proxy mode 2> /dev/null || echo "no such setting"; }
picture() { import -window root "$shots/linux-$1.png"; }
until_is() { local end=$((SECONDS + $1)) wanted=$2; shift 2; until [ "$("$@")" = "$wanted" ]; do [ $SECONDS -lt $end ] || return 1; sleep 0.25; done; }
press() { # The search ends without the key if any window closes just then, for example a tooltip.
  for _ in 1 2 3; do xdotool search --onlyvisible --name '^OnionHop$' windowactivate --sync key --clearmodifiers "$1" && return; sleep 0.5; done
}


# What the page says is read as a screen reader does it.
says() { python3 ci/read-window.py "$id" 2> /dev/null; }
says_that() { says | grep -qxE "$1" && echo yes || echo no; }
button() { python3 ci/read-window.py "$id" "$1" 2> "$work/button.txt"; check "the button '$1' can be pressed" 0 $?; }
relay() { says | sed -n "s/^$1: //p" | head -1; } # relay <the word in front of it in its box>
route() { echo "$(relay 'First relay') | $(relay Middle) | $(relay Exit)"; }
address() { says | grep -xE '([0-9]{1,3}\.){3}[0-9]{1,3}|[0-9a-f]*:[0-9a-f:]+' | head -1; }
country() { python3 ci/country-of.py "$folder/tor" "$1" 2> /dev/null || echo "no address"; }
through_tor() { curl -s --max-time 60 --retry 3 --retry-all-errors --socks5-hostname 127.0.0.1:9050 "$@"; }
downloaded() { says | sed -n '/^Downloaded$/,/^Uploaded$/p' | grep -m1 -E '^[0-9.]+.*[kMG]B$' | tr -cd '0-9.A-Za-z' | sed 's/kB/ 1000/; s/MB/ 1000000/; s/GB/ 1000000000/' | awk '{ printf "%d", $1 * $2 }'; }
programs() { pgrep -fc "^$folder/"; }
listening() { ss -ltnH | grep -cE '127\.0\.0\.1:(9050|9080) '; }

open() { # Bash lets a program in the background ignore Ctrl+C, so that is taken back first.
  python3 -c 'import os, signal, sys; signal.signal(signal.SIGINT, signal.SIG_DFL); os.execv(sys.argv[1], sys.argv[1:])' "$app" "$@" > "$work/app.txt" 2>&1 < /dev/null &
  id=$!
}

second_start() {
  local began=$SECONDS
  timeout 30 "$app" > "$work/second.txt" 2>&1
  check "a second start ends with 0" 0 $?
  until_is 10 yes visible
  check "and the window can be seen ($((SECONDS - began)) s)" yes "$(visible)"
}

ends_with() { # ends_with <code> <what was done>
  local began=$SECONDS
  timeout 30 tail --pid=$id -f /dev/null
  if kill -0 $id 2> /dev/null; then check "$2 ends the program" yes no; kill -9 $id; fi
  wait $id
  check "$2 ends it with $1 ($((SECONDS - began)) s)" "$1" $?
  check "no Tor is left" 0 "$(tors)"
  check "and no other program and no port of it" "0 0" "$(programs) $(listening)"
}

say "== Without a tray"
open
until_is 40 yes visible
check "the window opens" yes "$(visible)"
sleep 3
picture 1-start
press ctrl+2
sleep 1
picture 2-settings
xdotool search --onlyvisible --name '^OnionHop$' windowminimize
until_is 5 no visible
check "it can be minimized" no "$(visible)"
second_start
wmctrl -c OnionHop
until_is 5 no visible
sleep 1
check "closed, it is minimized and not gone" "no 1" "$(visible) $(listed)"
second_start
check "there is one OnionHop" 1 "$(pgrep -fc "^$app")"
kill -TERM $id
ends_with 130 SIGTERM
check "the place of the window is saved" 1 "$(find ~/.config/OnionHop-preview -name window-state.json | wc -l)"
[ -s "$work/app.txt" ] && say "$(tail -20 "$work/app.txt" | sed 's/^/      /')"

say "== With a tray"
cat > "$work/tray.py" <<'PY'
import dbus, dbus.service, sys
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

NAME = "org.kde.StatusNotifierWatcher"

class Watcher(dbus.service.Object):
    @dbus.service.method(NAME, in_signature="s", sender_keyword="sender")
    def RegisterStatusNotifierItem(self, item, sender=None):
        print(item if item.startswith(":") or "." in item else sender, flush=True)
        self.StatusNotifierItemRegistered(item)

    @dbus.service.signal(NAME, signature="s")
    def StatusNotifierItemRegistered(self, item):
        pass

    @dbus.service.method("org.freedesktop.DBus.Properties", in_signature="ss", out_signature="v")
    def Get(self, interface, name):
        return {"IsStatusNotifierHostRegistered": dbus.Boolean(True), "ProtocolVersion": dbus.Int32(0)}.get(name, dbus.Array([], signature="s"))

    @dbus.service.method("org.freedesktop.DBus.Properties", in_signature="s", out_signature="a{sv}")
    def GetAll(self, interface):
        return {"IsStatusNotifierHostRegistered": dbus.Boolean(True), "ProtocolVersion": dbus.Int32(0), "RegisteredStatusNotifierItems": dbus.Array([], signature="s")}

DBusGMainLoop(set_as_default=True)
bus = dbus.SessionBus()
name = dbus.service.BusName(NAME, bus)
Watcher(bus, "/StatusNotifierWatcher")
GLib.MainLoop().run()
PY
python3 "$work/tray.py" > "$work/items.txt" 2> "$work/tray-errors.txt" &
sleep 2
open --minimized
until_is 30 1 grep -c . "$work/items.txt"
sleep 5
check "with --minimized there is a sign and no window" "1 no 0" "$(grep -c . "$work/items.txt") $(visible) $(listed)"
item=$(head -1 "$work/items.txt")
menu=$(gdbus call --session --dest "$item" --object-path /StatusNotifierItem --method org.freedesktop.DBus.Properties.Get org.kde.StatusNotifierItem Menu | grep -o "/[A-Za-z0-9/_]*" | head -1)
gdbus call --session --dest "$item" --object-path "$menu" --method com.canonical.dbusmenu.GetLayout 0 -- -1 "[]" > "$work/menu.txt" 2>&1
say "      its menu: $(grep -oE "'label': <'[^']*'>" "$work/menu.txt" | sed "s/'label': <'//; s/'>//" | paste -sd '|')"
second_start
wmctrl -c OnionHop
until_is 5 no visible
sleep 1
check "closed, only the sign is left" "no 0" "$(visible) $(listed)"
signs=$(grep -c . "$work/items.txt")
timeout 30 "$app" --minimized > "$work/second.txt" 2>&1
check "a second start with --minimized ends with 0" 0 $?
sleep 2
check "and shows nothing, neither a window nor another sign" "no 0 $signs" "$(visible) $(listed) $(grep -c . "$work/items.txt")"
second_start
timeout 40 "$app" --shutdown-existing > /dev/null 2>&1
check "--shutdown-existing ends with 0" 0 $?
ends_with 0 "it"
[ -s "$work/tray-errors.txt" ] && say "$(tail -5 "$work/tray-errors.txt" | sed 's/^/      /')"

say "== With the real Tor"
before=$(mode)
choices=~/.config/OnionHop-preview/preferences.json
answers() { grep -c answeredFirstQuestions "$choices"; }
check "nobody has answered the first questions yet" 0 "$(answers)"
open
until_is 40 yes visible
sleep 2
picture 3-asked-again
press ctrl+2
press ctrl+Return
press ctrl+1
sleep 3
picture 3-connecting
check "whoever connects has answered them" 1 "$(answers)"
until_is 180 "'manual'" mode
check "connected, the desktop has the proxy" "'manual'" "$(mode)"
check "one Tor runs" 1 "$(tors)"
check "a page through Tor says so" true "$(through_tor https://check.torproject.org/api/ip | jq -r .IsTor)"
sleep 2
picture 4-connected

# The button "Refresh IP" of the drawing. The address in the picture is that of the exit, asked for through Tor.
xdotool search --onlyvisible --name '^OnionHop$' mousemove --window %1 597 320 click 1
sleep 12
picture 5-address

# A press on the first relay opens the list of the bridges. Here a list is a window of its own, and the tests do not have those.
# It covers a part of the card that is empty otherwise, so there is more than one colour then.
eval "$(xdotool search --onlyvisible --name '^OnionHop$' getwindowgeometry --shell)"
covered() { [ "$(import -window root -crop "300x20+$((X + 620))+$((Y + 172))" png:- | identify -format %k -)" -gt 1 ] && echo yes || echo no; }
check "no list is open" no "$(covered)"
xdotool mousemove $((X + 500)) $((Y + 257)) click 1
sleep 1
picture 6-list-by-mouse
check "a click on the first relay opens its list" yes "$(covered)"
xdotool key Escape
sleep 1
check "Escape closes it" no "$(covered)"
press ctrl+2
press ctrl+1
sleep 1
xdotool key Tab Tab Return
sleep 1
picture 7-list-by-keyboard
check "and so does Enter" yes "$(covered)"
xdotool key Escape
sleep 1
picture 8-list-closed
check "Escape closes this one too" no "$(covered)"
news=~/.config/OnionHop-preview/newest-version.txt
until_is 60 yes eval '[ -e "$news" ] && echo yes'
check "after half a minute it has asked for a new version" 1 "$(grep -c "^20..-" "$news")"
check "a preview asks for previews, although nobody has chosen that" Preview "$(sed -n 2p "$news")"
check "and knows none that is newer than itself: below the time and the kind of versions stands nothing" 2 "$(wc -l < "$news")"

say "== What Home says about the connection"
check "the headline" yes "$(says_that 'Only your browser goes through Tor')"
say "      the relays: $(route)"
check "all three relays are named" 0 "$(route | grep -cE 'Not known yet|Tor chooses|Any country|^ \||\|  \||\| $')"
check "the address belongs to the country of the exit" "$(relay Exit)" "$(country "$(address)")"
before_loading=$(downloaded)
loaded=$(through_tor -r 0-4999999 https://archive.torproject.org/tor-package-archive/tor-0.4.8.12.tar.gz | wc -c)
grown() { [ $(($(downloaded) - before_loading)) -ge $((loaded * 9 / 10)) ] && echo yes; } # The page rounds.
until_is 15 yes grown
check "the amount grows with what is loaded ($loaded bytes, from $before_loading to $(downloaded))" yes "$([ "$loaded" -gt 1000000 ] && grown)"
[ "$(downloaded)" -gt 0 ] || say "      the row says: $(says | grep -A9 '^Time connected$' | paste -sd '|')"
picture 9-amounts

old=$(address)
button "New Identity"
sleep 1
picture 10-new-identity
other_address() { [ -n "$(address)" ] && [ "$(address)" != "$old" ] && echo yes; }
until_is 60 yes other_address
check "New Identity: another address" yes "$(other_address)"
say "      the relays: $(route)"
check "the address belongs to the country of the exit" "$(relay Exit)" "$(country "$(address)")"
picture 11-other-route

# The third stop of the keyboard is the exit: nobody can choose the middle one.
press ctrl+2
press ctrl+1
sleep 1
xdotool key Tab Tab Tab Return
sleep 1
xdotool type --delay 100 germ
sleep 1
picture 12-germany
xdotool key Return
in_germany() { [ "$(relay Exit) $(country "$(address)")" = "Germany Germany" ] && echo yes; }
until_is 60 yes in_germany
check "a chosen exit country arrives" "Germany Germany" "$(relay Exit) $(country "$(address)")"
check "also for the next page" Germany "$(country "$(through_tor https://check.torproject.org/api/ip | jq -r .IP)")"
picture 13-in-germany

press ctrl+Return
until_is 20 0 tors
check "disconnected, no Tor is left" "0 0" "$(tors) $(listening)"
check "the proxy is as before" "$before" "$(mode)"
until_is 5 yes says_that 'Your traffic is not going through Tor'
check "and the page says so" "yes yes" "$(says_that 'Your traffic is not going through Tor') $(visible)"
picture 14-disconnected
press ctrl+Return
until_is 180 "'manual'" mode
check "it connects again" "'manual'" "$(mode)"
kill -TERM $id
ends_with 130 "SIGTERM while connected"
check "the proxy is as before" "$before" "$(mode)"

open
until_is 40 yes visible
sleep 2
press ctrl+Return
until_is 30 1 tors
check "Tor has started" 1 "$(tors)"
kill -INT $id
ends_with 130 "SIGINT while connecting"
check "the proxy is as before" "$before" "$(mode)"

say "== New bridges after a failure"
# This address belongs to nobody, so the only bridge never answers. The lists are taken away, because the connection above has
# loaded new ones and nobody gets others within the hour.
choose() { jq ". + $1" "$choices" > "$work/choices.json" && mv "$work/choices.json" "$choices"; }
choose '{"bridges.use": "own", "bridges.country": "IR", "connect.timeout": "30"}'
echo '{"bridges": [{"text": "192.0.2.1:443 0123456789ABCDEF0123456789ABCDEF01234567"}]}' > ~/.config/OnionHop-preview/bridges.json
rm -f ~/.config/OnionHop-preview/public-bridges.json
fails() {
  open
  until_is 40 yes visible
  sleep 2
  press ctrl+Return
  until_is 90 yes says_that 'Ask Tor for bridges'
  sleep 1
}
fails
button "Ask Tor for bridges"
sleep 1
button "Load new lists"
until_is 10 yes says_that 'OnionHop loads the lists\..*'
check "new lists are on their way" yes "$(says_that 'OnionHop loads the lists\..*')"
kill -TERM $id
ends_with 130 "SIGTERM while new lists are loaded"
fails
picture 15-failed
say "      it says: $(says | grep -E -A1 'answered|reached|stuck' | head -2 | paste -sd ' ')"
button "Ask Tor for bridges"
sleep 1
picture 16-what-the-provider-sees
button "Load new lists"
until_is 150 yes says_that 'New lists of bridges are here\.'
picture 17-lists
check "new lists came" yes "$(says_that 'New lists of bridges are here\.')"
check "and are kept" yes "$([ -s ~/.config/OnionHop-preview/public-bridges.json ] && echo yes)"
xdotool key Escape
sleep 1
button "Ask Tor for bridges"
sleep 1
button "Ask Tor for bridges"
until_is 90 yes says_that 'Tor has sent [0-9]+ bridges?\.'
picture 18-from-tor
check "Tor has sent bridges" yes "$(says_that 'Tor has sent [0-9]+ bridges?\.')"
button "Try again"
until_is 240 "'manual'" mode
check "with them it connects" "'manual' yes" "$(mode) $(visible)"
check "and the only bridge is not the only way any more" 0 "$(grep -c '"own"' "$choices")"
sleep 2
picture 19-connected-again
say "      the relays: $(says | grep -E '^(First relay|Bridge|Middle|Exit): ' | paste -sd '|')"

# The tunnel comes later, so the connection does not take this choice. From the first line of the list a step up leads to the last.
not_taken() { says_that '.*Whole computer.* comes in a later version\. The connection goes on as before\.'; }
button "Mode: Only your browser"
sleep 1
xdotool key Up Return
until_is 20 yes not_taken
check "a choice that the connection does not take is said" yes "$(not_taken)"
check "and the connection goes on" "'manual' 1 yes" "$(mode) $(tors) $(says_that 'Only your browser goes through Tor')"
picture 20-not-taken
button "Mode: Whole computer"
sleep 1
xdotool key Down Return
until_is 20 no not_taken
check "back to the old choice, there is nothing to say" "no yes" "$(not_taken) $(says_that 'Mode: Only your browser')"
timeout 40 "$app" --shutdown-existing > /dev/null 2>&1
ends_with 0 "--shutdown-existing while connected"
check "the proxy is as before" "$before" "$(mode)"

say "== What this version cannot do yet"
choose '{"coverage.mode": "computer"}'
open
until_is 40 yes visible
sleep 2
press ctrl+Return
until_is 20 yes says_that 'This preview cannot do that yet'
check "the page says that the tunnel comes later" yes "$(says_that 'This preview cannot do that yet')"
picture 21-not-yet
button "Only my browser this time"
until_is 240 "'manual'" mode
sleep 2
check "the browser can use Tor all the same" "'manual' yes" "$(mode) $(says_that 'Only your browser goes through Tor')"
check "and the choice stays for later" 1 "$(grep -c '"coverage.mode": "computer"' "$choices")"
picture 22-only-the-browser
timeout 40 "$app" --shutdown-existing > /dev/null 2>&1
ends_with 0 "--shutdown-existing while connected"
check "the proxy is as before" "$before" "$(mode)"
choose '{"coverage.mode": "browser"}'

say "== The end right after the start"
choose '{"start.connect": true}'
for pause in 0 0.3 1; do
  open
  until_is 40 yes visible
  sleep $pause
  kill -TERM $id
  ends_with 130 "SIGTERM $pause s after the window has come"
done
check "the proxy is as before" "$before" "$(mode)"
choose '{"start.connect": false}'

say "== A crash"
report=~/.config/OnionHop-preview/crash-report.txt
check "nothing has crashed until now" no "$([ -e "$report" ] && echo yes || echo no)"
DOTNET_STARTUP_HOOKS="$PWD/artifacts/crash/crash-on-request.dll" CRASH_WHEN="$work/crash-now" open
until_is 40 yes visible
sleep 2
press ctrl+Return
until_is 180 "'manual'" mode
check "connected, the desktop has the proxy" "'manual'" "$(mode)"
touch "$work/crash-now"
ends_with 134 "a crash while connected"
check "the proxy is as before" "$before" "$(mode)"
check "the report says what has happened" 1 "$(grep -c "InvalidOperationException: On request" "$report")"
check "and neither the address nor the folder of the user" 0 "$(grep -cF -e 203.0.113.9 -e "$HOME" "$report")"
say "$(sed 's/^/      /' "$report")"
rm "$report"
check "the user has a file that can be opened" yes "$([ -e "$choices" ] && echo yes || echo no)"
DOTNET_STARTUP_HOOKS="$PWD/artifacts/crash/crash-on-request.dll" CRASH_AT=System.Text.Encodings.Web open
ends_with 134 "a crash while this file is opened"
check "there is a report too" 1 "$(grep -c "InvalidOperationException: On request" "$report")"
open
until_is 40 yes visible
check "after it the window opens again" yes "$(visible)"
kill -TERM $id
ends_with 130 SIGTERM

if [ -e "$work/failed" ]; then say RED; else say GREEN; fi
