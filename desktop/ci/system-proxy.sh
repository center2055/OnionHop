#!/usr/bin/env bash
# Tests the proxy setting of a real desktop with real browsers: bash ci/system-proxy.sh <name of the desktop>
# It changes the settings of the computer, so the tests run only on machines of GitHub that are thrown away afterwards.
# The result stands in the summary of the run and in artifacts/system-proxy.txt.
set -uo pipefail
cd "$(dirname "$0")/.."
desktop=$1
result=artifacts/system-proxy.txt
mkdir -p artifacts

if dotnet build tests/OnionHop.Tests -c Release -v quiet --nologo > "$result" 2>&1; then
  dotnet artifacts/bin/OnionHop.Tests/release/OnionHop.Tests.dll -noLogo -noColor -showLiveOutput -method "*RealSystemProxyTests*" 2>&1 | tee "$result"
fi

# Skipped tests are counted, because a run in which all of them are skipped proves nothing.
total=$(sed -n 's/^ *OnionHop.Tests *\(Total: .*\), Time.*/\1/p' "$result" | tail -1)
case "$total" in
  "Total: "[1-9]*"Errors: 0, Failed: 0,"*) color=GREEN ;;
  *) color=RED ;;
esac
{
  echo "## $color on $desktop"
  echo "${total:-The tests did not run.}"
  echo '```'
  grep -E 'error|\[FAIL\]|\[SKIP\]' "$result" | sed 's/^ *//' | sort -u | head -40
  echo '```'
} | tee -a "${GITHUB_STEP_SUMMARY:-/dev/null}"
