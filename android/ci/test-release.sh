#!/usr/bin/env bash
# Rehearses a release with a throwaway key, a pretended GitHub and a repository in a temporary folder.
# Usage: ci/test-release.sh <folder with the unsigned APKs>
set -euo pipefail
apks="$(cd "$1" && pwd)"; android="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
fail() { echo "FAILED: $*"; exit 1; }
must_fail() { local text="$1"; shift; if "$@" >"$work/out" 2>&1; then fail "this should not work: $*"; fi
  grep -q "$text" "$work/out" || { cat "$work/out"; fail "expected: $text"; }; echo "OK: refused, $text"; }

# A copy of what the scripts read, with a repository of its own as "origin". The copy knows an older version.
git init -q --bare -b master "$work/origin"; git init -q -b master "$work/repo"; cd "$work/repo"
git config user.name test; git config user.email test@example.invalid
mkdir -p android/app; cp -r "$android/ci" "$android/release-notes.md" android/; cp "$android/app/build.gradle.kts" android/app/
echo '{"versionCode": 1, "versionName": "0.0.1"}' >android/latest.json
. android/ci/release-version.sh
sed -i "1s/.*/# $version_title/" android/release-notes.md
git add -A; git commit -q -m start; git remote add origin "$work/origin"; git push -q origin master

# Remembers one release: its state is "draft" or "public".
mkdir "$work/bin"; cat >"$work/bin/gh" <<'GH'
#!/usr/bin/env bash
echo "$*" >>"$CALLS"
case "$*" in
  "api --paginate "*) if [ -e "$STATE" ]; then draft=false; [ "$(cat "$STATE")" = public ] || draft=true
      echo "[{\"id\": 7, \"tag_name\": \"$TAG\", \"draft\": $draft}]"; else echo '[]'; fi ;;
  "api -X DELETE "*) rm "$STATE" ;;
  api*) exit 1 ;;
  "release create "*) [ ! -e "$STATE" ] || exit 1; echo draft >"$STATE"; [ -z "${UPLOAD_FAILS:-}" ] || exit 1 ;;
  "release edit "*) echo public >"$STATE" ;;
  "release view "*) sort "$SUMS" ;;
esac
GH
chmod +x "$work/bin/gh"
export PATH="$work/bin:$PATH" CALLS="$work/calls" STATE="$work/state" SUMS="$work/signed/SHA256SUMS.txt"
export GITHUB_REPOSITORY=center2055/OnionHop GITHUB_SHA="$(git rev-parse HEAD)" GITHUB_REF=refs/heads/master

TAG=android-99 bash android/ci/check-release.sh
must_fail "must look like" env TAG=android-3.13.0 bash android/ci/check-release.sh
must_fail "must look like" env TAG=android-beta-2 bash android/ci/check-release.sh
must_fail "Only master" env TAG=android-99 GITHUB_REF=refs/heads/android bash android/ci/check-release.sh

password="Throwaway-$RANDOM$RANDOM"
keytool -genkeypair -keystore "$work/key" -storepass "$password" -alias onionhop -keyalg RSA -keysize 2048 -validity 1 \
  -dname CN=Throwaway 2>/dev/null
export ONIONHOP_KEYSTORE_BASE64="$(base64 "$work/key")"$'\r\n' ONIONHOP_KEYSTORE_PASSWORD="$password"$'\r\n'
must_fail "wrong signer" bash android/ci/sign-release.sh "$apks" "$work/other-key"
digest="$(keytool -exportcert -keystore "$work/key" -storepass "$password" -alias onionhop 2>/dev/null | sha256sum | cut -d ' ' -f 1)"
sed -i "s/^certificate=.*/certificate=$digest/" android/ci/sign-release.sh; git commit -qam "the throwaway key"
must_fail "belong together" env ONIONHOP_KEYSTORE_PASSWORD=wrong-password bash android/ci/sign-release.sh "$apks" "$work/wrong"
must_fail "both secrets" env -u ONIONHOP_KEYSTORE_PASSWORD bash android/ci/sign-release.sh "$apks" "$work/none"
bash android/ci/sign-release.sh "$apks" "$work/signed" 2>&1 | tee "$work/sign.log"
[ "$(ls "$work/signed" | wc -l)" = 5 ] || fail "expected four APKs and their checksums"
if grep -q "$password" "$work/sign.log"; then fail "the password is in the log"; fi

git push -q origin master; : >"$CALLS"
export TAG=android-99
if UPLOAD_FAILS=1 bash android/ci/publish-release.sh "$work/signed" >/dev/null 2>&1; then fail "a failed upload went unnoticed"; fi
[ "$(cat "$STATE")" = draft ] || fail "public although the upload failed"
: >"$CALLS"; bash android/ci/publish-release.sh "$work/signed"
[ "$(cat "$STATE")" = public ] || fail "not public"
grep -E '^release (create|edit)' "$CALLS" | cut -c 1-60
[ "$(grep -n -- '--draft ' "$CALLS" | cut -d : -f 1)" -lt "$(grep -n -- '--draft=false' "$CALLS" | cut -d : -f 1)" ] || fail "public before the files were there"
[ "$(grep -c -- '--latest=false' "$CALLS")" = 2 ] || fail "it could become the latest release"
[ "$(git -C "$work/origin" show master:android/latest.json | jq -r .versionCode)" = "$version_code" ] || fail "latest.json did not change"
[ "$(git -C "$work/origin" log -1 --format='%an' master)" = center2055 ] || fail "somebody else changed latest.json"
commits="$(git -C "$work/origin" rev-list --count master)"; : >"$CALLS"
bash android/ci/publish-release.sh "$work/signed" >/dev/null
if grep -q 'release create\|DELETE' "$CALLS"; then fail "a second try touched the public release"; fi
[ "$(git -C "$work/origin" rev-list --count master)" = "$commits" ] || fail "a second try changed latest.json again"
echo "OK: a release works from the check to latest.json"
