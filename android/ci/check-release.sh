#!/usr/bin/env bash
# Stops a release that cannot work before the long tests start. TAG is empty when nothing gets published.
set -euo pipefail
cd "$(dirname "$0")/.."
. ci/release-version.sh
[ "$GITHUB_REF" = refs/heads/master ] || { echo "Only master can be released, this is $GITHUB_REF"; exit 1; }
# For the owner, who approves the signing: what is new, and did only the right people change it?
last="$(git tag --list 'android-*' --sort=-creatordate | head -n 1)"
{ echo "## Look at this before you approve the signing"; echo
  echo "$version_name ($version_code), commit $(git rev-parse --short HEAD). Changes in \`android/\` and \`.github/\` since ${last:-the beginning}:"; echo
  git log --format='- %h %an, %ad: %s' --date=short ${last:+"$last"..HEAD} -- . ../.github
  echo; [ -z "$last" ] || echo "All of it: https://github.com/$GITHUB_REPOSITORY/compare/$last...$(git rev-parse HEAD)"
} | tee -a "${GITHUB_STEP_SUMMARY:-/dev/null}"
[ -n "$TAG" ] || { echo "No tag: $version_name gets signed, but not published"; exit 0; }

# A tag with a dot in its number looks like an update of the desktop app to people on its preview channel.
[[ "$TAG" =~ ^android-(beta-)?[0-9]+$ ]] || { echo "The tag must look like android-beta-2 or android-2, not $TAG"; exit 1; }
if gh api "repos/$GITHUB_REPOSITORY/git/ref/tags/$TAG" --silent 2>/dev/null; then echo "The tag $TAG exists already"; exit 1; fi

published="$(jq -er .versionCode latest.json)"
[ "$version_code" -gt "$published" ] || { echo "Raise appVersionCode: $version_code is not above $published"; exit 1; }
title="$(head -n 1 release-notes.md)"
[ "$title" = "# OnionHop for Android $version_name" ] || { echo "release-notes.md is about another version: $title"; exit 1; }
echo "$version_name ($version_code) can become $TAG"
