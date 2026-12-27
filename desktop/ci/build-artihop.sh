#!/usr/bin/env bash
# Builds ArtiHop as versions.json says, because its programs do not exist anywhere:
#   bash ci/build-artihop.sh <system, such as linux-x64> <folder with the other programs>
# Needs git, jq and cargo, which the machines of GitHub have.
set -euo pipefail
cd "$(dirname "$0")/.."
system=$1 folder=$2

entry=$(jq -c --arg system "$system" '.builds[] | select(.program == "ArtiHop") | { source: .sources[0], commands: [.targets[] | select(.system == $system) | .commands[]] }' versions.json)
value() { jq -r "$1" <<< "$entry" | tr -d '\r'; }

cd "$(mktemp -d)"
git clone --quiet "$(value .source.address)" ArtiHop
git -C ArtiHop checkout --quiet "$(value .source.commit)"
value '.commands[]' | sed "s|{folder}|'$folder'|g" > build.sh
bash -e build.sh
