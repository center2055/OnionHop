# Sourced by the release scripts: reads the version that app/build.gradle.kts names.
gradle="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/app/build.gradle.kts"
version_name="$(sed -n 's/^val appVersionName = "\([0-9A-Za-z.-]*\)"$/\1/p' "$gradle")"
version_code="$(sed -n 's/^val appVersionCode = \([0-9_]*\)$/\1/p' "$gradle" | tr -d _)"
# The title of the release. It must not say "beta", see check-release.sh.
version_title="OnionHop for Android ${version_name/-beta./ Preview }"
[[ -n "$version_name" && "$version_code" =~ ^[0-9]+$ ]] || { echo "No version found in $gradle"; exit 1; }
