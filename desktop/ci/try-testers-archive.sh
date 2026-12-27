#!/usr/bin/env bash
# Tries an archive of ci/testers-archive.sh as a tester does, on a computer that has never seen OnionHop:
#   bash ci/try-testers-archive.sh <folder with the archive and its checksum>
# On Linux that is a small Debian in a container, without libicu and as a user of a service whose home is empty. On Windows
# the folder has blanks and an umlaut in its name. It connects with the real Tor.
# It changes the proxy and makes files, so it runs only on a machine of GitHub. It never fails, because every failed run
# sends a mail: what came out is in testers-result.txt, which the workflow puts into the summary of the run.
set -uo pipefail
archives=$(cd "$1" && pwd)
cd "$(dirname "$0")/.."

if [ "${CI:-}" != true ] || [ -z "${ONIONHOP_DISPOSABLE_MACHINE:-}" ]; then
  echo "This changes the computer, so it runs only on machines that are thrown away afterwards."
  exit 0
fi

result="$PWD/artifacts/testers-result.txt"
work=$(mktemp -d)
mkdir -p artifacts
: > "$result"
failed=0

hide() { sed -E 's/\b(127\.[0-9.]+)\b/<\1>/g; s/(^|[^<0-9.])([0-9]{1,3}\.){3}[0-9]{1,3}/\1[ip]/g; s/<(127\.[0-9.]+)>/\1/g; s/([0-9a-fA-F]{1,4}:){2,}[0-9a-fA-F:]+/[ip]/g'; }
say() { printf '%s\n' "$@" | hide | tee -a "$result"; }
check() { # check <what it should be> <expected> <what came out>
  if [ "$2" = "$3" ]; then say "ok    $1"; else say "WRONG $1: expected '$2', got '$3'"; failed=1; fi
}
finish() {
  if [ "$failed" = 0 ]; then say GREEN; else say RED; fi
  exit 0
}
until_seen() { for _ in $(seq "$2"); do grep -q "$1" "$work/out.txt" 2> /dev/null && return 0; sleep 1; done; return 1; }
page() { curl -s --max-time 60 --retry 3 --retry-all-errors --socks5-hostname 127.0.0.1:9050 https://check.torproject.org/api/ip | jq -r .IsTor | tr -d '\r'; }

# The names and contents of all files in the folder of the program.
contents() { (cd "$1" && find . -type f -print0 | sort -z | xargs -0 sha256sum); }

shown() { # what everybody is asked to send back, and the errors if there are some
  grep -E '^\[|did not work|^Connected via' "$work/out.txt" | sed 's/^/      /'
  tail -20 "$work/err.txt" | sed 's/^/      /'
}

archive=$(find "$archives" -maxdepth 1 \( -name '*.zip' -o -name '*.tar.gz' \) | head -1)
if [ -z "$archive" ]; then failed=1; say "There is no archive."; finish; fi
say "== $(basename "$archive"), $(($(wc -c < "$archive") / 1000000)) MB"
check "its checksum fits" 0 "$(cd "$archives" && sha256sum --quiet -c ./*.sha256 > /dev/null 2>&1; echo $?)"

if [ "${RUNNER_OS:-}" = Windows ]; then
  place="$work/Neuer Ordner für Bäcker ä"
  mkdir -p "$place"
  # As the Explorer does it.
  powershell -NoProfile -Command "Expand-Archive -LiteralPath '$(cygpath -w "$archive")' -DestinationPath '$(cygpath -w "$place")'"
  folder=$(find "$place" -mindepth 1 -maxdepth 1 -type d | head -1)
  proxy() { powershell -NoProfile -Command "(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings').ProxyEnable" | tr -d '\r'; }
  settings() { ls -A "$APPDATA" "$LOCALAPPDATA" "$USERPROFILE" | sort; }
  before=$(contents "$folder") proxy_before=$(proxy) settings_before=$(settings)
  : > "$work/out.txt"
  (
    echo connect
    until_seen 'Connected via' 240
    page > "$work/page.txt"
    proxy > "$work/proxy.txt"
    echo disconnect
    echo quit
  ) | (cd "$place" && env -u DOTNET_ROOT timeout 400 "$folder/OnionHopV3.Cli.exe") > "$work/out.txt" 2> "$work/err.txt"
  check "it ends with 0" 0 "${PIPESTATUS[1]}"
  check "the proxy was set meanwhile" 1 "$(cat "$work/proxy.txt")"
  check "the proxy is as before" "$proxy_before" "$(proxy)"
  check "none of its programs is left" 0 "$(tasklist //FO CSV //NH | grep -ciE '^"(tor|lyrebird|artihop|OnionHopV3\.Cli)\.exe"')"
  check "it leaves only the folders in the README" "OnionHop OnionHop-preview OnionHop-preview" "$(comm -13 <(echo "$settings_before") <(settings) | tr '\n' ' ' | sed 's/ $//')"
  check "beside the preview it leaves only the empty note" "system-proxy-before.txt 0" "$(cd "$LOCALAPPDATA/OnionHop" && find . -type f -printf '%P %s\n')"
else
  folder="$work/$(basename "$archive" .tar.gz)"
  tar -xzf "$archive" -C "$work"
  mkdir "$work/home" "$work/tmp"
  before=$(contents "$folder")
  # The user may write everywhere here. So if the program puts something beside itself, it is seen.
  sudo chown -R 5000:5000 "$folder" "$work/home" "$work/tmp"
  chmod 755 "$work"
  : > "$work/out.txt"
  docker pull -q debian:stable-slim > /dev/null
  check "the small Debian has no libicu" 0 "$(docker run --rm debian:stable-slim sh -c 'ls /usr/lib/*/libicu* 2> /dev/null | wc -l')"
  docker run --rm --init --name tester --network host -v "$folder:/onionhop" -v "$work/home:/var/lib/onionhop" -v "$work/tmp:/tmp" debian:stable-slim sh -c '
    useradd --system --uid 5000 --no-create-home --home-dir /var/lib/onionhop onionhop
    exec setpriv --reuid onionhop --regid onionhop --clear-groups env HOME=/var/lib/onionhop /onionhop/OnionHopV3.Cli connect' \
    > "$work/out.txt" 2> "$work/err.txt" < /dev/null &
  id=$!
  until_seen 'Press Ctrl+C' 240
  page > "$work/page.txt"
  docker stop -t 60 tester > /dev/null
  wait $id
  check "it ends with 0" 0 $?
  # Without a desktop there is no proxy to set, so no note about it either.
  check "it leaves only the folders in the README" ".config/OnionHop-preview .local/share/OnionHop-preview" "$(cd "$work/home" && sudo find . -mindepth 1 ! -path ./.config ! -path ./.local ! -path ./.local/share -prune -printf '%P\n' | sort | tr '\n' ' ' | sed 's/ $//')"
  check "nothing is left in the folder for temporary files" 0 "$(sudo ls -A "$work/tmp" | wc -l)"
  sudo chown -R "$(id -u)" "$folder"
fi

check "it connects" 1 "$(grep -c 'Connected via' "$work/out.txt")"
check "a page through Tor says so" true "$(cat "$work/page.txt")"
check "it has written nothing beside itself" "$(sha256sum <<< "$before")" "$(contents "$folder" | sha256sum)"
check "it has the page for testers" yes "$([ -s "$folder/README-testers.txt" ] && echo yes || echo no)"
say "      with $([ -d "$folder/artihop" ] && echo "" || echo "no ")ArtiHop, $(find "$folder/licences" -type f | wc -l) texts of licences"
say "$(shown)"
finish
