#!/usr/bin/env bash
# Signs the release APKs. Usage: ci/sign-release.sh <folder with the unsigned APKs> <new folder>
# Needs ONIONHOP_KEYSTORE_BASE64 and ONIONHOP_KEYSTORE_PASSWORD in the environment and never prints them.
set -euo pipefail
in="$1"; out="$2"
. "$(dirname "$0")/release-version.sh"
# The certificate of the release key. It is public: phones only take an update that has the same one.
certificate=3c418dbb6493eac459de44997c14d7d0ae25fa947d72e77797fb16666aadf01a
[ -n "${ONIONHOP_KEYSTORE_BASE64:-}" ] && [ -n "${ONIONHOP_KEYSTORE_PASSWORD:-}" ] \
  || { echo "The environment android-release does not have both secrets"; exit 1; }

tools="$ANDROID_HOME/build-tools/$(ls "$ANDROID_HOME/build-tools" | sort -V | tail -n 1)"
key="$(mktemp)"; trap 'rm -f "$key"' EXIT
base64 -d <<<"$ONIONHOP_KEYSTORE_BASE64" >"$key" || { echo "ONIONHOP_KEYSTORE_BASE64 is not Base64"; exit 1; }
unset ONIONHOP_KEYSTORE_BASE64

mkdir "$out"
for device in arm64-v8a armeabi-v7a universal x86_64; do
  apk="$in/app-$device-release-unsigned.apk"; signed="$out/OnionHop-Android-$version_name-$device.apk"
  package="$("$tools/aapt2" dump badging "$apk" | sed -n '1s/ platformBuildVersionName.*//p')"
  [ "$package" = "package: name='io.github.center2055.onionhop' versionCode='$version_code' versionName='$version_name'" ] \
    || { echo "$apk is not the expected app: $package"; exit 1; }
  "$tools/zipalign" -c -P 16 4 "$apk" >/dev/null || { echo "$apk is not aligned"; exit 1; }
  # A password with a line break at its end, as a pipe from PowerShell leaves it, is still the right password.
  ONIONHOP_KEYSTORE_PASSWORD="$(tr -d '\r\n' <<<"$ONIONHOP_KEYSTORE_PASSWORD")" \
    "$tools/apksigner" sign --ks "$key" --ks-key-alias onionhop --ks-pass env:ONIONHOP_KEYSTORE_PASSWORD \
    --v4-signing-enabled false --out "$signed" "$apk" >/dev/null 2>&1 \
    || { echo "Could not sign $apk. Do the key and the password belong together?"; exit 1; }
  signer="$(env -u ONIONHOP_KEYSTORE_PASSWORD "$tools/apksigner" verify --print-certs "$signed" 2>/dev/null \
    | sed -n 's/.*certificate SHA-256 digest: //p' | sort -u)"
  [ "$signer" = "$certificate" ] || { echo "$signed has the wrong signer: $signer"; exit 1; }
  echo "Signed: $(basename "$signed")"
done
(cd "$out" && sha256sum *.apk >SHA256SUMS.txt && cat SHA256SUMS.txt)
