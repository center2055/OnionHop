#!/usr/bin/env bash
# Packs the program that ci/app-windows.ps1 has built and used, for people who try the window: bash ci/window-archive.sh
# The archive and its checksum are then in artifacts/window. It is not a release, see ci/testers-archive.sh.
set -euo pipefail
cd "$(dirname "$0")/.."

version=$(dotnet msbuild src/OnionHop.App/OnionHop.App.csproj -getProperty:Version | tr -d '\r')
name="OnionHop-preview-$version-window-win-x64"
target="$PWD/artifacts/window"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir -p "$target"

grep -q "version $version)" ci/README-window.txt || { echo "ci/README-window.txt names another version than $version."; exit 1; }
cp -R artifacts/app "$work/$name"
rm -f "$work/$name"/*.pdb "$work/$name"/*.xml
sed 's/\r*$/\r/' ci/README-window.txt > "$work/$name/README.txt"
cp ../LICENSE "$work/$name/licences/onionhop.txt"
for file in OnionHopV3.exe OnionHopHelper.exe vpn/sing-box.exe tor/tor.exe tor/pluggable_transports/lyrebird.exe tor/geoip \
  licences/tor.txt licences/lyrebird.txt licences/sing-box.txt licences/wintun.txt; do
  [ -s "$work/$name/$file" ] || { echo "$file is missing."; exit 1; }
done

cd "$work"
7z a -bso0 -bsp0 "$target/$name.zip" "$name"
cd "$target"
sha256sum "$name.zip" > "$name.sha256"
cat "$name.sha256"
