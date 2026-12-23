# Sourced by the test scripts that use the app the way a person does. They set pkg and out first.

# Tries a command once a second until it works or the time is up: wait_until <seconds> <command...>
wait_until() {
  local end=$((SECONDS + $1)); shift
  until "$@"; do
    [ "$SECONDS" -lt "$end" ] || return 1
    sleep 1
  done
}

install_app() { adb install -r -g "$(ls app/build/outputs/apk/preview/*x86_64*.apk | head -n 1)"; }
open_app() { adb shell am start -W -n "$pkg/io.github.center2055.onionhop.MainActivity"; }

# Taps the middle of the element with exactly this text, and scrolls down to it if needed. Looks twice, because the
# button moves for a moment when the state changes.
tap() {
  local found seen
  for _ in 1 2 3 4 5 6 7 8; do
    found=0; on_screen "$1" || found=$?
    case "$found" in
      0)
        seen="$x $y"
        if on_screen "$1" && [ "$x $y" = "$seen" ]; then
          adb shell input tap "$x" "$y"
          return 0 # Without the 0 it would be the script's exit status when finish calls this.
        fi
        ;;
      1) adb shell input swipe 160 500 160 200 1000 ;; # slowly, or the list flies past the element
    esac
    sleep 1
  done
  echo "FAILED: \"$1\" is not on the screen"; return 1
}
# Turns the switch over, whatever it was.
block_while_connecting() {
  tap Settings
  tap "Block internet while connecting"
  tap Home
}
# Leaves the middle of the element in x and y. Returns 1 if it is not there, and 2 if the screen could not be read:
# scrolling on without having looked would miss the element.
on_screen() {
  save_screen || return 2
  read -r x y < <(python3 - "$out/ui.xml" "$1" <<'PY'
import re, sys, xml.etree.ElementTree as tree
for node in tree.parse(sys.argv[1]).iter("node"):
    if sys.argv[2] in (node.get("text"), node.get("content-desc")):
        a, b, c, d = map(int, re.findall(r"\d+", node.get("bounds")))
        print((a + c) // 2, (b + d) // 2)
        break
PY
)
}
# Android writes no file while something on the screen moves. The last one must not pass for the screen of now.
save_screen() {
  timeout 30 adb shell 'rm -f /sdcard/ui.xml; uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; [ -s /sdcard/ui.xml ]' || return 1
  adb exec-out cat /sdcard/ui.xml > "$out/ui.xml"
}

# Prints all texts of the screen under a title.
screen_texts() {
  save_screen || return 0
  echo "$1:"
  python3 - "$out/ui.xml" <<'PY' | hide_addresses
import sys, xml.etree.ElementTree as tree
for node in tree.parse(sys.argv[1]).iter("node"):
    text = node.get("text") or node.get("content-desc")
    if text:
        print("  " + text.replace("\n", " "))
PY
}

# Asks the probe app, see ProbeProvider.kt. A connection that hangs is given up, because the next one may work.
probe_uri=content://io.github.center2055.onionhop.probe
probe() { timeout 20 adb shell content call --uri "$probe_uri" --method "$1" | grep -o "$1=[a-z]*" || true; }
tor_is() { answer="$(probe tor)"; [ "$answer" = "tor=$1" ]; }

# For everything that ends up in public logs.
hide_addresses() { sed -E 's/([0-9]{1,3}\.){3}[0-9]{1,3}/[ip]/g; s/([0-9a-fA-F]{0,4}:){3,}[0-9a-fA-F]{0,4}/[ip]/g'; }
