#!/usr/bin/env bash
# Packs the command line for testers: bash ci/testers-archive.sh <system, such as linux-x64>
# The archive and its checksum are then in artifacts/testers. It is not a release: OnionHop 3 would offer that as a new
# version to everybody who has switched on previews.
set -euo pipefail
cd "$(dirname "$0")/.."
system=$1

version=$(dotnet msbuild src/OnionHop.Cli/OnionHop.Cli.csproj -getProperty:Version | tr -d '\r')
name="OnionHop-preview-$version-$system"
target="$PWD/artifacts/testers"
work=$(mktemp -d)
rm -rf "$target"
mkdir -p "$target"

grep -q "version $version)" ci/README-testers.txt || { echo "ci/README-testers.txt names another version than $version."; exit 1; }
bash ci/build-command-line.sh "$system" "$work/$name"
cp ci/README-testers.txt "$work/$name/"
rm -f "$work/$name"/*.pdb "$work/$name"/*.xml

# Without these it would say after the unpacking what is missing, and a tester would be the first to see it.
for file in tor/geoip tor/geoip6 licences/onionhop.txt licences/dotnet.txt licences/tor.txt licences/lyrebird.txt licences/openssl.txt licences/libevent.txt; do
  [ -s "$work/$name/$file" ] || { echo "$file is missing."; exit 1; }
done

cd "$work"
if [ "$system" = win-x64 ]; then
  sed -i 's/\r*$/\r/' "$name/README-testers.txt"
  7z a -bso0 -bsp0 "$target/$name.zip" "$name"
else
  tar --owner=0 --group=0 -czf "$target/$name.tar.gz" "$name"
fi
cd "$target"
sha256sum "$name".* > "$name.sha256"
cat "$name.sha256"
ls -l "$target"
if [ -d "$work/$name/artihop" ]; then echo "With ArtiHop."; else echo "Without ArtiHop."; fi
