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

# It is one program made of many parts of others, and their licences want to be told. Most of them share a few texts.
cd ArtiHop
cargo metadata --format-version 1 --locked | jq -r '.packages[] | select(.source) | [.name, .version, .license // "see its text", (.manifest_path | gsub("\\\\"; "/") | sub("/[^/]*$"; ""))] | @tsv' | tr -d '\r' | sort -u > ../parts.txt
{
  echo "ArtiHop is built from these parts:"
  cut -f 1-3 ../parts.txt | tr '\t' ' '
  while IFS=$'\t' read -r _ _ _ place; do
    find "$place" -maxdepth 1 -type f \( -iname 'licen[sc]e*' -o -iname 'copying*' -o -iname 'notice*' -o -iname 'copyright*' \)
  done < ../parts.txt | tr '\n' '\0' | xargs -0 sha256sum | sort | awk '!seen[$1]++' | sed 's/^\\\{0,1\}[0-9a-f]* [ *]//' | while read -r text; do
    printf '\n\n---- %s ----\n\n' "$(basename "$(dirname "$text")")/$(basename "$text")"
    cat "$text"
  done
} > "$folder/licences/artihop-parts.txt"
