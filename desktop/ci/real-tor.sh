#!/usr/bin/env bash
# Tries OnionHop with the real programs in the real Tor network: bash ci/real-tor.sh [classes of tests]
# Gets the bundled programs of this system, builds ArtiHop, and runs RealTorTests, or the classes that are named. They print
# no addresses and no bridges.
# Never fails, because every failed run sends a mail: what came out is in the summary of the run and in real-tor-result.txt.
set -uo pipefail
cd "$(dirname "$0")/.."

tests=${*:-RealTorTests}
classes=()
for name in $tests; do classes+=(-class "*.$name"); done
result="$PWD/artifacts/real-tor-result.txt"
work=$(mktemp -d)
mkdir -p artifacts
: > "$result"

say() { printf '%s\n' "$@" | tee -a "$result"; }

finish() {
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    { echo "## $tests on $system: $1"; echo '```'; tail -c 30000 "$result"; echo '```'; } >> "$GITHUB_STEP_SUMMARY"
  fi
  exit 0
}

case "$(uname -s)-$(uname -m)" in
  Linux-x86_64) system=linux-x64 ;;
  Linux-aarch64) system=linux-arm64 ;;
  Darwin-x86_64) system=osx-x64 ;;
  Darwin-arm64) system=osx-arm64 ;;
  *) system=win-x64 ;;
esac

# The programs of ArtiHop do not exist anywhere, so it is built as versions.json says.
build_artihop() {
  local entry address commit
  entry=$(jq -c --arg system "$system" '.builds[] | select(.program == "ArtiHop") | { source: .sources[0], commands: [.targets[] | select(.system == $system) | .commands[]] }' versions.json) || return 1
  address=$(jq -r .source.address <<< "$entry" | tr -d '\r')
  commit=$(jq -r .source.commit <<< "$entry" | tr -d '\r')
  (
    set -e
    cd "$work"
    git clone --quiet "$address" ArtiHop
    git -C ArtiHop checkout --quiet "$commit"
    jq -r '.commands[]' <<< "$entry" | tr -d '\r' | sed "s|{folder}|'$1'|g" > build.sh
    bash -e build.sh
  )
}

if ! dotnet build OnionHop.slnx -c Release -v quiet --nologo; then
  say "The build failed."
  finish "NOTHING TRIED"
fi

package="$work/package"
if ! dotnet artifacts/bin/OnionHop.Fetch/release/OnionHop.Fetch.dll fetch "$system" "$package"; then
  say "The programs could not be fetched."
  finish "NOTHING TRIED"
fi
build_artihop "$package" || say "ArtiHop could not be built, so it was not tried."

if [ "$system" = win-x64 ]; then package=$(cygpath -w "$package"); fi
ONIONHOP_REAL_TOR="$package" dotnet artifacts/bin/OnionHop.Tests/release/OnionHop.Tests.dll -noLogo -noColor -showLiveOutput -parallel none "${classes[@]}" 2>&1 | tee -a "$result"
if [ "${PIPESTATUS[0]}" = 0 ]; then finish GREEN; else finish RED; fi
