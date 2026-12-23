#!/usr/bin/env bash
# Checks the native files inside finished APKs: the Tor Project's own bytes, no surprising dependencies, and 16 KB
# pages. Usage: ci/check-native.sh <folder with APKs>
set -euo pipefail
readelf="$(ls "$ANDROID_HOME"/ndk/30.0.16248370/toolchains/llvm/prebuilt/*/bin/llvm-readelf | head -n 1)"
fetch="$(cd "$(dirname "$0")/.." && pwd)/scripts/fetch-tor.sh"
for apk in "$1"/*.apk; do
  x="$(mktemp -d)"; unzip -q "$apk" 'lib/*/*' -d "$x"
  for so in "$x"/lib/*/*.so; do
    case "$so" in
      */libTor.so|*/libLyrebird.so)
        sha="$(sha256sum "$so" | cut -d ' ' -f 1)"
        grep -q "$sha" "$fetch" || { echo "$apk: $so is not the Tor Project's file"; exit 1; } ;;
    esac
    extra="$("$readelf" -d "$so" | sed -n 's/.*(NEEDED).*\[\(.*\)\]/\1/p' | grep -v -E '^lib(c|m|dl|log|android)\.so$' || true)"
    [ -z "$extra" ] || { echo "$so needs $extra"; exit 1; }
    "$readelf" -lW "$so" | awk '$1=="LOAD" && $NF!="0x4000" && $NF!="0x10000" {bad=1} END {exit bad}' \
      || { case "$so" in */armeabi-v7a/*) ;; *) echo "$so is not aligned to 16 KB pages"; exit 1 ;; esac; }
  done
  echo "$(basename "$apk"): $(ls "$x"/lib | tr '\n' ' ') $(du -h "$apk" | cut -f 1)"
  rm -rf "$x"
done
