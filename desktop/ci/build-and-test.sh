#!/usr/bin/env bash
# Builds everything and runs all tests: bash ci/build-and-test.sh [part of a test name]
# On GitHub it also writes what failed into the summary of the run.
set -uo pipefail
cd "$(dirname "$0")/.."

log=$(mktemp)
trap 'rm -f "$log"' EXIT

report() {
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
    printf '%s\n' "$@" >> "$GITHUB_STEP_SUMMARY"
  fi
}

if ! dotnet build OnionHop.slnx -c Release -v quiet --nologo 2>&1 | tee "$log"; then
  report "## RED: the build failed" '```' "$(grep -E 'error' "$log" | sort -u | head -40)" '```'
  exit 1
fi

failed=0
ran=0
for tests in OnionHop.Tests OnionHop.App.Tests; do
  # A test that stands still says nothing by itself, and then only the time limit of the step would be seen.
  if ! dotnet "artifacts/bin/$tests/release/$tests.dll" -noLogo -longRunning 60 ${1:+-method "*$1*"} 2>&1 | tee "$log"; then
    failed=1
    report "## RED: $tests" '```' "$(grep -E '\[FAIL\]|Total:' "$log" | sed 's/^ *//' | head -40)" '```'
  fi
  total=$(sed -n 's/.* Total: \([0-9]*\).*/\1/p' "$log" | tail -1)
  ran=$((ran + ${total:-0}))
done

# A name that fits no test must not look like success.
if [ "$ran" = 0 ]; then
  failed=1
  report "## RED: no test ran"
  echo "NO TEST RAN"
fi

if [ $failed = 0 ]; then
  report "## GREEN"
  echo "ALL GREEN"
fi
exit $failed
