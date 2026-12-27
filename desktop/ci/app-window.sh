# Reads and presses the window on a virtual desktop of Linux, for app-linux.sh and app-pages.sh: . ci/app-window.sh
# These results are public, so say takes every address out that is not of this computer.
export DISPLAY=:99 XDG_CURRENT_DESKTOP=GNOME LANG=C.UTF-8
shots="$PWD/artifacts/app-pictures"
result="$PWD/artifacts/app-result.txt"
folder="$PWD/artifacts/app"
app="$folder/OnionHopV3"
work=$(mktemp -d)
choices=~/.config/OnionHop-preview/preferences.json

say() { printf '%s\n' "$@" | sed -E 's/\b(127\.[0-9.]+)\b/<\1>/g; s/(^|[^<0-9.])([0-9]{1,3}\.){3}[0-9]{1,3}/\1[ip]/g; s/<(127\.[0-9.]+)>/\1/g; s/([0-9a-fA-F]{1,4}:){3,}[0-9a-fA-F:]+|([0-9a-fA-F]{1,4}:)+:[0-9a-fA-F:]*/[ip]/g' | tee -a "$result"; }

# check <what it should be> <expected> <what came out>
check() { if [ "$2" = "$3" ]; then say "ok    $1"; else say "WRONG $1: expected '$2', got '$3'"; touch "$work/failed"; fi; }

on_a_desktop() { # on_a_desktop <script>: it runs again inside, with its first argument "inside"
  pgrep -x Xvfb > /dev/null || { Xvfb :99 -screen 0 1280x800x24 > /dev/null 2>&1 & sleep 2; }
  dbus-run-session -- bash "ci/$1" inside
}

start_desktop() { # The app only answers read-window.py if something for blind people is on.
  openbox > /dev/null 2>&1 &
  sleep 1
  gdbus call --session --dest org.a11y.Bus --object-path /org/a11y/bus --method org.freedesktop.DBus.Properties.Set org.a11y.Status IsEnabled "<true>" > /dev/null
}

visible() { [ -n "$(xdotool search --onlyvisible --name '^OnionHop$' 2> /dev/null)" ] && echo yes || echo no; }
tors() { pgrep -xc tor; }
mode() { gsettings get org.gnome.system.proxy mode 2> /dev/null || echo "no such setting"; }
proxy_port() { gsettings get "org.gnome.system.proxy.$1" port; } # proxy_port socks
picture() { import -window root "$shots/linux-$1.png"; }
until_is() { local end=$((SECONDS + $1)) wanted=$2; shift 2; until [ "$("$@")" = "$wanted" ]; do [ $SECONDS -lt $end ] || return 1; sleep 0.25; done; }
press() { # The search ends without the key if any window closes just then, for example a tooltip.
  for _ in 1 2 3; do timeout 10 xdotool search --onlyvisible --name '^OnionHop$' windowactivate --sync key --clearmodifiers "$1" && return; sleep 0.5; done
  say "      '$1' was not pressed. In front is: $(xdotool getactivewindow getwindowname 2>&1 | head -1)"
}

# What the page says is read as a screen reader does it.
says() { timeout 30 python3 -W ignore ci/read-window.py "$id" "$@" 2> /dev/null; }
says_that() { says | grep -qxE "$1" && echo yes || echo no; }
button() { python3 ci/read-window.py "$id" "$1" 2> "$work/button.txt"; check "the button '$1' can be pressed" 0 $?; }
relay() { says | sed -n "s/^$1: //p" | head -1; } # relay <the word in front of it in its box>
route() { echo "$(relay 'First relay') | $(relay Middle) | $(relay Exit)"; }
address() { says | grep -xE '([0-9]{1,3}\.){3}[0-9]{1,3}|[0-9a-f]*:[0-9a-f:]+' | head -1; }
country() { python3 ci/country-of.py "$folder/tor" "$1" 2> /dev/null || echo "no address"; }
through_tor() { curl -s --max-time 60 --retry 3 --retry-all-errors --socks5-hostname 127.0.0.1:9050 "$@"; }
programs() { pgrep -fc "^$folder/"; }
listening() { ss -ltnH | grep -cE '127\.0\.0\.1:(9050|9080) '; }
choose() { jq ". + $1" "$choices" > "$work/choices.json" && mv "$work/choices.json" "$choices"; } # What the user would choose on the page Settings.

open() { # Bash lets a program in the background ignore Ctrl+C, so that is taken back first.
  python3 -c 'import os, signal, sys; signal.signal(signal.SIGINT, signal.SIG_DFL); os.execv(sys.argv[1], sys.argv[1:])' "$app" "$@" > "$work/app.txt" 2>&1 < /dev/null &
  id=$!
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
