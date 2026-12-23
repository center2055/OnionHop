#!/usr/bin/env bash
# Publishes the signed APKs as TAG and then changes latest.json on master, so the apps hear of the version.
# Usage: ci/publish-release.sh <folder with the signed APKs>
set -euo pipefail
signed="$(cd "$1" && pwd)"
cd "$(dirname "$0")/.."
. ci/release-version.sh
(cd "$signed" && sha256sum -c SHA256SUMS.txt)
notes="$(mktemp)"; tail -n +2 release-notes.md >"$notes"
kind=(--latest=false); [[ "$version_name" == *-* ]] && kind+=(--prerelease)

# This also works after a try that failed halfway: a public release stays, an unfinished draft of this tag goes.
releases="$(gh api --paginate "repos/$GITHUB_REPOSITORY/releases" \
  | jq -r --arg tag "$TAG" '.[] | select(.tag_name == $tag) | "\(.id) \(.draft)"')"
if ! grep -q ' false$' <<<"$releases"; then
  while read -r id _; do
    [ -z "$id" ] || gh api -X DELETE "repos/$GITHUB_REPOSITORY/releases/$id"
  done <<<"$releases"
  # A draft first: the release becomes public only once every file is there.
  gh release create "$TAG" --draft --target "$GITHUB_SHA" --title "OnionHop for Android $version_name" \
    --notes-file "$notes" "${kind[@]}" "$signed"/*.apk "$signed/SHA256SUMS.txt"
fi
there="$(gh release view "$TAG" --json assets --jq '.assets[] | select(.name | endswith(".apk")) | "\(.digest | ltrimstr("sha256:"))  \(.name)"' | sort)"
[ "$there" = "$(sort "$signed/SHA256SUMS.txt")" ] || { echo "GitHub has other files than the signed ones"; exit 1; }
gh release edit "$TAG" --draft=false "${kind[@]}"

git config user.name center2055
git config user.email 144978980+center2055@users.noreply.github.com
for try in 1 2 3; do
  git fetch -q origin master && git checkout -q -B master origin/master
  jq -nc --argjson code "$version_code" --arg name "$version_name" '{versionCode: $code, versionName: $name}' >latest.json
  if git diff --quiet -- latest.json; then exit 0; fi
  git commit -q -m "Android: $version_name is out" -- latest.json
  git push -q origin master && exit 0
  sleep 5
done
echo "The release is public, but latest.json on master still has to be changed"; exit 1
