#!/usr/bin/env bash
# Fetches the Tor Project's Android expert bundles, checks SHA-256 and the signature, and puts Tor, lyrebird and the
# GeoIP file where the app build expects them. Usage: scripts/fetch-tor.sh [--skip-gpg]
set -euo pipefail
cd "$(dirname "$0")/.."

TOR_BROWSER_VERSION="16.0.4"
SIGNING_KEY="EF6E286DDA85EA2A4BA7DE684E2C6E8793298290"
GEOIP_SHA256="7a86edc26ee017a58775a5370b0d27274203288c860134aae23b7fc6ca35801b"
# bundle architecture, Android ABI, SHA-256 of the bundle, of libTor.so and of lyrebird
BUNDLES="
aarch64 arm64-v8a b2f633359e1484912cd4edf5ea1290aebb0a9f3f1993f4efcf73cb8fe3e9b9b0 21a1fe7c9fe71a8895adf4b60d0491173e043c40ad63905a2f86b22ef26c0822 7386c845289e1df7ac0f8c143b9492e04d215971e4e812906c669080a7533f71
armv7 armeabi-v7a b4790014395aa1c0c05a01961069bc71b54a3ba6b50684cf4d78d3327d0a753f 7dcd7295398eca634ecff5b9ca4159dcb1df8f736e4c278b55df46ea68fc94b6 ef4ed93b9d2a21d3ce3d236300a32747b8eff08842a2ccec6c5157bcee0b8762
x86_64 x86_64 012130ae0cdc85ac53447e2b0b27741622a3472406e831ffebf4f4deab0b7e46 76c99ae24af20661af40f91c5cd69244364dd12565bd73d439e498de3b2e4376 9f18e44bc0d1a2f7c4c7961276af70578fe9484e61c9895c7e6b7b14875b5360
"
check() { echo "$1  $2" | sha256sum -c --quiet - || { echo "SHA-256 mismatch: $2" >&2; exit 1; }; }

skip_gpg=0; [ "${1:-}" = "--skip-gpg" ] && skip_gpg=1
work="$PWD/.tor-bundles"; mkdir -p "$work"
if [ "$skip_gpg" = 0 ]; then
  GNUPGHOME="$(mktemp -d)"; export GNUPGHOME; chmod 700 "$GNUPGHOME"
  trap 'gpgconf --kill all 2>/dev/null || true; rm -rf "$GNUPGHOME"' EXIT
  gpg --batch --quiet --import scripts/torbrowser-signing-key.asc
fi

fetch() { # file name
  local base
  for base in "https://dist.torproject.org/torbrowser" "https://archive.torproject.org/tor-package-archive/torbrowser"; do
    curl -fsSL --retry 4 -o "$work/$1.part" "$base/$TOR_BROWSER_VERSION/$1" && mv "$work/$1.part" "$work/$1" && return 0
  done
  echo "Could not download $1" >&2; exit 1
}

mkdir -p app/src/main/assets/tor app/src/main/assets/licenses/tor
while read -r arch abi bundle_sha tor_sha lyrebird_sha; do
  [ -n "$arch" ] || continue
  name="tor-expert-bundle-android-$arch-$TOR_BROWSER_VERSION.tar.gz"
  [ -f "$work/$name" ] || fetch "$name"
  check "$bundle_sha" "$work/$name"
  if [ "$skip_gpg" = 0 ]; then
    [ -f "$work/$name.asc" ] || fetch "$name.asc"
    gpg --batch --status-fd 1 --verify "$work/$name.asc" "$work/$name" 2>/dev/null \
      | grep -q "^\[GNUPG:\] VALIDSIG .* $SIGNING_KEY\$" || { echo "Bad signature: $name" >&2; exit 1; }
  fi
  x="$work/$arch"; rm -rf "$x"; mkdir -p "$x"; tar -xzf "$work/$name" -C "$x"
  check "$tor_sha" "$x/tor/libTor.so"
  check "$lyrebird_sha" "$x/tor/pluggable_transports/lyrebird"
  dst="app/src/main/jniLibs/$abi"; mkdir -p "$dst"
  # Android only extracts files named lib*.so, and an app may only execute files from that folder.
  cp "$x/tor/libTor.so" "$dst/libTor.so"
  cp "$x/tor/pluggable_transports/lyrebird" "$dst/libLyrebird.so"
  if [ "$arch" = x86_64 ]; then
    check "$GEOIP_SHA256" "$x/data/geoip"
    cp "$x/data/geoip" app/src/main/assets/tor/geoip
    cp "$x"/docs/*.txt app/src/main/assets/licenses/tor/
  fi
  rm -rf "$x"
  echo "$abi: tor and lyrebird from Tor Browser $TOR_BROWSER_VERSION"
done <<< "$BUNDLES"
