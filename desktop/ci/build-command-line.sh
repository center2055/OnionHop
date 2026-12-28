#!/usr/bin/env bash
# Puts the command line into a new folder, with all programs that it starts and the texts of their licences:
#   bash ci/build-command-line.sh <system, such as linux-x64> <new folder> [without-artihop]
# OnionHop.Fetch compares the programs with the checksums in versions.json. ArtiHop has to be built, so the system should be
# that of this machine. If that does not work, the folder is without it and everything else still works.
set -euo pipefail
cd "$(dirname "$0")/.."
system=$1 folder=$2 artihop=${3:-}

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
dotnet build tools/OnionHop.Fetch -c Release -v quiet --nologo
dotnet artifacts/bin/OnionHop.Fetch/release/OnionHop.Fetch.dll fetch "$system" "$work/package"
dotnet publish src/OnionHop.Cli -c Release -r "$system" --self-contained -v quiet --nologo -o "$folder"

# On Linux the helper and its tunnel program come along. The other archives of the preview have no tunnel.
others="Wintun dnstt"
case "$system" in
  linux-*) bash ci/build-linux-helper.sh "$system" "$folder" ;;
  *) rm -rf "$work/package/vpn" "$work/package/licences/sing-box.txt" "$work/package/licences/wintun.txt"; others+=" sing-box" ;;
esac
if [ -z "$artihop" ]; then bash ci/build-artihop.sh "$system" "$work/package" || echo "ArtiHop could not be built."; fi
cp -R "$work/package/." "$folder/"

cp ../LICENSE "$folder/licences/onionhop.txt"
jq -r --arg others "$others" '.programs[] | select(.name | IN($others | split(" ")[]) | not) | "\(.name) \(.version)\n  Licence: \(.licence)\n  \(.licenceAddress)\n  Source: \(.source)\n"' versions.json | tr -d '\r' > "$folder/licences/README.txt"
runtimes=$(dotnet --list-runtimes | tr -d '\r' | sed -n 's/^Microsoft\.NETCore\.App .*\[\(.*\)\]$/\1/p' | tail -1 | tr '\\' '/')
cat "$runtimes/../../LICENSE.txt" "$runtimes/../../ThirdPartyNotices.txt" > "$folder/licences/dotnet.txt"
